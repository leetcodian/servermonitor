using System.Diagnostics;
using Microsoft.Extensions.Options;
using ServerMonitor.Worker.Models;
using ServerMonitor.Worker.Options;

namespace ServerMonitor.Worker.Services;

public sealed class FileScanService
{
    private static readonly HashSet<string> ExcludedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin",
        "$WinREAgent",
        ".git",
        ".nuget",
        "AppData",
        "bin",
        "node_modules",
        "obj",
        "System Volume Information"
    };

    private readonly CollectorOptions _options;
    private readonly Dictionary<string, long> _previousFolderSizes = new(StringComparer.OrdinalIgnoreCase);

    public FileScanService(IOptions<CollectorOptions> options)
    {
        _options = options.Value;
    }

    public async Task<FileScanResult> ScanAsync(IEnumerable<string> directories, int largeFileThresholdMb, int staleFileDays, CancellationToken cancellationToken)
    {
        var watchDirectories = ResolveWatchDirectories(directories).ToArray();
        var useRemote = _options.CollectionMode.Equals("remote", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(_options.RemoteHost)
            && !string.IsNullOrWhiteSpace(_options.RemoteUsername)
            && !string.IsNullOrWhiteSpace(_options.RemotePassword);

        if (useRemote)
        {
            return await ScanRemoteAsync(watchDirectories, largeFileThresholdMb, staleFileDays, cancellationToken);
        }

        return await ScanLocalAsync(watchDirectories, largeFileThresholdMb, staleFileDays, cancellationToken);
    }

    private async Task<FileScanResult> ScanLocalAsync(IReadOnlyCollection<string> directories, int largeFileThresholdMb, int staleFileDays, CancellationToken cancellationToken)
    {
        var result = new FileScanResult();
        var thresholdBytes = largeFileThresholdMb * 1024L * 1024L;
        var staleCutoff = DateTimeOffset.UtcNow.AddDays(-staleFileDays);

        foreach (var root in directories.Where(Directory.Exists))
        {
            long totalSize = 0;
            var folder = new FolderScanItem { Path = root };

            await foreach (var filePath in EnumerateFilesSafeAsync(root, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();

                FileInfo fileInfo;
                try
                {
                    fileInfo = new FileInfo(filePath);
                }
                catch
                {
                    continue;
                }

                totalSize += fileInfo.Length;
                var isLarge = fileInfo.Length >= thresholdBytes;
                var isStale = fileInfo.LastWriteTimeUtc < staleCutoff.UtcDateTime;

                folder.FileCount += 1;
                folder.LargeFileCount += isLarge ? 1 : 0;
                folder.StaleFileCount += isStale ? 1 : 0;

                result.Files.Add(new FileScanItem
                {
                    Path = filePath,
                    DirectoryPath = fileInfo.DirectoryName ?? root,
                    Extension = fileInfo.Extension,
                    SizeMb = Math.Round(fileInfo.Length / 1024D / 1024D, 2),
                    CreatedAtEpoch = new DateTimeOffset(fileInfo.CreationTimeUtc).ToUnixTimeSeconds(),
                    ModifiedAtEpoch = new DateTimeOffset(fileInfo.LastWriteTimeUtc).ToUnixTimeSeconds(),
                    IsLarge = isLarge,
                    IsStale = isStale
                });
            }

            folder.SizeGb = Math.Round(totalSize / 1024D / 1024D / 1024D, 2);
            folder.GrowthBytes = totalSize - _previousFolderSizes.GetValueOrDefault(root);
            _previousFolderSizes[root] = totalSize;
            result.Folders.Add(folder);
        }

        result.Files = result.Files.OrderByDescending(item => item.SizeMb).Take(200).ToList();
        result.TopLargestFiles = result.Files.Take(20).ToList();
        result.Folders = result.Folders.OrderByDescending(item => item.SizeGb).Take(20).ToList();
        result.Duplicates = [];
        return result;
    }

    private static async IAsyncEnumerable<string> EnumerateFilesSafeAsync(
        string root,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var stack = new Stack<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = stack.Pop();

            IEnumerable<string> directories;
            try
            {
                directories = Directory.EnumerateDirectories(current);
            }
            catch
            {
                continue;
            }

            foreach (var directory in directories)
            {
                if (ShouldSkipDirectory(root, directory))
                {
                    continue;
                }

                stack.Push(directory);
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(current);
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return file;
                await Task.Yield();
            }
        }
    }

    private async Task<FileScanResult> ScanRemoteAsync(IReadOnlyCollection<string> directories, int largeFileThresholdMb, int staleFileDays, CancellationToken cancellationToken)
    {
        if (directories.Count == 0)
        {
            return new FileScanResult();
        }

        var mappedDrives = directories
            .Select(GetDriveRoot)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        string? connectedTarget = null;
        var failures = new List<string>();
        foreach (var target in GetRemoteTargets())
        {
            try
            {
                foreach (var driveRoot in mappedDrives)
                {
                    await DisconnectShareAsync(driveRoot, target);
                    await ConnectShareAsync(driveRoot, target, cancellationToken);
                }

                connectedTarget = target;
                break;
            }
            catch (Exception ex)
            {
                failures.Add($"{target}: {ex.Message}");
            }
        }

        if (string.IsNullOrWhiteSpace(connectedTarget))
        {
            throw new InvalidOperationException($"Failed to connect remote file shares. {string.Join(" | ", failures)}");
        }

        try
        {
            var uncDirectories = directories.Select(path => ToUncPath(path, connectedTarget)).ToArray();
            var result = await ScanLocalAsync(uncDirectories, largeFileThresholdMb, staleFileDays, cancellationToken);

            foreach (var folder in result.Folders)
            {
                folder.Path = FromUncPath(folder.Path, connectedTarget);
            }

            foreach (var file in result.Files)
            {
                file.Path = FromUncPath(file.Path, connectedTarget);
                file.DirectoryPath = FromUncPath(file.DirectoryPath, connectedTarget);
            }

            foreach (var duplicate in result.Duplicates)
            {
                duplicate.Files = duplicate.Files.Select(path => FromUncPath(path, connectedTarget)).ToList();
            }

            return result;
        }
        finally
        {
            foreach (var driveRoot in mappedDrives)
            {
                await DisconnectShareAsync(driveRoot, connectedTarget);
            }
        }
    }

    private async Task ConnectShareAsync(string driveRoot, string remoteTarget, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("/c");
        startInfo.ArgumentList.Add($"net use {ToAdminShare(driveRoot, remoteTarget)} {_options.RemotePassword} /user:{_options.RemoteUsername} /persistent:no");

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
            }
        });

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(cancellationToken);

        _ = await stdoutTask;
        var stderr = await stderrTask;

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Failed to connect remote share {driveRoot}: {stderr}");
        }
    }

    private async Task DisconnectShareAsync(string driveRoot, string remoteTarget)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("/c");
        startInfo.ArgumentList.Add($"net use {ToAdminShare(driveRoot, remoteTarget)} /delete /y");

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        await process.WaitForExitAsync();
    }

    private string ToUncPath(string path, string remoteTarget)
    {
        var driveRoot = GetDriveRoot(path);
        if (string.IsNullOrWhiteSpace(driveRoot))
        {
            return path;
        }

        var relative = path.Substring(driveRoot.Length).TrimStart('\\');
        var baseUnc = ToAdminShare(driveRoot, remoteTarget);
        return string.IsNullOrWhiteSpace(relative) ? baseUnc : $@"{baseUnc}\{relative}";
    }

    private string FromUncPath(string path, string remoteTarget)
    {
        var prefix = $@"\\{remoteTarget}\";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        var remainder = path.Substring(prefix.Length);
        var separatorIndex = remainder.IndexOf('\\');
        var share = separatorIndex >= 0 ? remainder[..separatorIndex] : remainder;
        if (!share.EndsWith("$", StringComparison.OrdinalIgnoreCase) || share.Length < 2)
        {
            return path;
        }

        var drive = char.ToUpperInvariant(share[0]) + ":";
        var tail = separatorIndex >= 0 ? remainder[separatorIndex..] : string.Empty;
        return drive + tail;
    }

    private string ToAdminShare(string driveRoot, string remoteTarget)
    {
        var driveLetter = char.ToLowerInvariant(driveRoot[0]);
        return $@"\\{remoteTarget}\{driveLetter}$";
    }

    private IEnumerable<string> GetRemoteTargets()
    {
        var serverNameHost = _options.ServerName.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty;
        return new[]
        {
            _options.RemoteHost,
            _options.SourceHostLock,
            _options.SourceIpLock,
            serverNameHost
        }
        .Where(item => !string.IsNullOrWhiteSpace(item))
        .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string GetDriveRoot(string path)
    {
        var root = Path.GetPathRoot(path);
        return string.IsNullOrWhiteSpace(root) ? string.Empty : root.TrimEnd('\\');
    }

    private IEnumerable<string> ResolveWatchDirectories(IEnumerable<string> configuredDirectories)
    {
        var directories = configuredDirectories
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (directories.Length > 0)
        {
            return directories;
        }

        var systemDriveRoot = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:";
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var importantDirectories = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(userProfile, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Path.Combine(systemDriveRoot, "Users"),
            Path.Combine(systemDriveRoot, "inetpub"),
            Path.Combine(systemDriveRoot, "SQL2022"),
            Path.Combine(systemDriveRoot, "ErrorLog"),
            Path.Combine(systemDriveRoot, "edb"),
            Path.Combine(systemDriveRoot, "Logs"),
            Path.Combine(systemDriveRoot, "Temp"),
            Path.Combine(systemDriveRoot, "Windows", "Temp"),
            Path.Combine(systemDriveRoot, "ProgramData")
        };

        return importantDirectories
            .Where(path => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static bool ShouldSkipDirectory(string scanRoot, string directoryPath)
    {
        if (string.Equals(scanRoot.TrimEnd('\\'), directoryPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var directoryName = Path.GetFileName(directoryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return !string.IsNullOrWhiteSpace(directoryName) && ExcludedDirectoryNames.Contains(directoryName);
    }

}
