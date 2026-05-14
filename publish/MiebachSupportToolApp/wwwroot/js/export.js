(function () {
  function formatValue(value) {
    if (value === null || value === undefined) return "";
    if (typeof value === "object") return JSON.stringify(value);
    return String(value);
  }

  function escapeHtml(value) {
    return formatValue(value)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;")
      .replace(/'/g, "&#39;");
  }

  function sanitizeFilename(value) {
    return String(value || "dashboard")
      .replace(/[^\w.-]+/g, "_")
      .replace(/_+/g, "_")
      .replace(/^_+|_+$/g, "");
  }

  function downloadBlob(filename, content, mimeType) {
    const blob = new Blob([content], { type: mimeType });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = filename;
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
    URL.revokeObjectURL(url);
  }

  function toOverviewRows(payload) {
    const snapshot = payload?.data?.overview?.snapshot || {};
    const reportMetrics = payload?.data?.report?.metrics || {};

    return [
      { metric: "Server", value: payload.serverName || "" },
      { metric: "Period", value: payload.period || "" },
      { metric: "Filter", value: payload.filterLabel || "Latest data" },
      { metric: "Exported At", value: new Date().toLocaleString() },
      { metric: "Captured At", value: snapshot.captured_at || "" },
      { metric: "CPU Current (%)", value: snapshot.cpu_current ?? "" },
      { metric: "CPU Average (%)", value: snapshot.cpu_average ?? "" },
      { metric: "Memory Usage (%)", value: snapshot.memory_usage_percent ?? "" },
      { metric: "Memory Used (MB)", value: snapshot.memory_used_mb ?? "" },
      { metric: "Bandwidth (Mbps)", value: snapshot.bandwidth_usage_mbps ?? "" },
      { metric: "Uptime (seconds)", value: snapshot.uptime_seconds ?? "" },
      { metric: "Report Avg CPU (%)", value: reportMetrics.avg_cpu ?? "" },
      { metric: "Report Avg Memory (%)", value: reportMetrics.avg_memory ?? "" },
      { metric: "Report Peak CPU (%)", value: reportMetrics.peak_cpu ?? "" },
      { metric: "Report Peak Memory (%)", value: reportMetrics.peak_memory ?? "" }
    ];
  }

  function normalizeRows(rows, columns) {
    return (rows || []).map((row) => {
      const normalized = {};
      columns.forEach((column) => {
        normalized[column] = formatValue(row?.[column]);
      });
      return normalized;
    });
  }

  function buildExportFilename(payload, extension) {
    const parts = [
      sanitizeFilename(payload?.serverName || "server"),
      sanitizeFilename(payload?.period || "period"),
      new Date().toISOString().replace(/[:.]/g, "-")
    ];

    return `${parts.join("_")}.${extension}`;
  }

  function exportExcel(payload) {
    const workbook = XLSX.utils.book_new();
    const addSheet = (name, rows, columns) => {
      const worksheet = XLSX.utils.json_to_sheet(normalizeRows(rows, columns));
      XLSX.utils.book_append_sheet(workbook, worksheet, name.slice(0, 31));
    };

    addSheet("Overview", toOverviewRows(payload), ["metric", "value"]);
    addSheet("Timeseries", payload?.data?.timeseries || [], ["captured_at", "cpu_current", "memory_usage_percent", "cpu_average"]);
    addSheet("Disks", payload?.data?.overview?.disks || [], ["mount_point", "total_gb", "used_gb", "free_gb", "usage_percent"]);
    addSheet("Processes", payload?.data?.processes || [], ["process_name", "cpu_percent", "memory_mb", "status"]);
    addSheet("Largest Files", payload?.data?.files || [], ["file_path", "directory_path", "file_size_mb", "modified_at_fs", "is_large", "is_stale"]);
    addSheet("Folders", payload?.data?.folders || [], ["folder_path", "size_gb", "file_count", "large_file_count", "stale_file_count", "growth_bytes", "captured_at"]);
    addSheet("Active Alerts", payload?.data?.alerts || [], ["severity", "alert_type", "message", "last_seen_at", "metric_name", "metric_value", "threshold_value"]);
    addSheet("Resolved Alerts", payload?.data?.resolvedAlerts || [], ["severity", "alert_type", "message", "resolved_at", "metric_name", "metric_value", "threshold_value"]);

    XLSX.writeFile(workbook, buildExportFilename(payload, "xlsx"));
  }

  function buildHtmlTable(title, rows, columns) {
    const headers = columns.map((column) => `<th>${escapeHtml(column)}</th>`).join("");
    const body = (rows || []).map((row) => {
      const cells = columns.map((column) => `<td>${escapeHtml(row?.[column])}</td>`).join("");
      return `<tr>${cells}</tr>`;
    }).join("");

    return `
      <h3>${escapeHtml(title)}</h3>
      <table>
        <thead><tr>${headers}</tr></thead>
        <tbody>${body}</tbody>
      </table>
    `;
  }

  function exportWord(payload) {
    const html = `
      <html>
        <head>
          <meta charset="utf-8" />
          <style>
            body { font-family: Calibri, Arial, sans-serif; color: #222; }
            h1, h2, h3 { margin: 0 0 10px; }
            .meta { margin-bottom: 16px; }
            table { width: 100%; border-collapse: collapse; margin-bottom: 18px; }
            th, td { border: 1px solid #d9d9d9; padding: 6px; text-align: left; font-size: 12px; }
            th { background: #f2f5fa; }
          </style>
        </head>
        <body>
          <h1>Server Monitoring Export</h1>
          <div class="meta">
            <strong>Server:</strong> ${escapeHtml(payload.serverName || "")}<br />
            <strong>Period:</strong> ${escapeHtml(payload.period || "")}<br />
            <strong>Filter:</strong> ${escapeHtml(payload.filterLabel || "Latest data")}<br />
            <strong>Exported At:</strong> ${escapeHtml(new Date().toLocaleString())}
          </div>
          ${buildHtmlTable("Overview", toOverviewRows(payload), ["metric", "value"])}
          ${buildHtmlTable("Disks", payload?.data?.overview?.disks || [], ["mount_point", "total_gb", "used_gb", "free_gb", "usage_percent"])}
          ${buildHtmlTable("Top Processes", payload?.data?.processes || [], ["process_name", "cpu_percent", "memory_mb", "status"])}
          ${buildHtmlTable("Largest Files", payload?.data?.files || [], ["file_path", "directory_path", "file_size_mb", "modified_at_fs"])}
          ${buildHtmlTable("Folders", payload?.data?.folders || [], ["folder_path", "size_gb", "file_count", "large_file_count"])}
          ${buildHtmlTable("Active Alerts", payload?.data?.alerts || [], ["severity", "alert_type", "message", "last_seen_at"])}
          ${buildHtmlTable("Resolved Alerts", payload?.data?.resolvedAlerts || [], ["severity", "alert_type", "message", "resolved_at"])}
        </body>
      </html>
    `;

    downloadBlob(buildExportFilename(payload, "doc"), html, "application/msword;charset=utf-8");
  }

  function addPdfTable(doc, title, rows, columns, startY) {
    doc.setFontSize(11);
    doc.text(title, 40, startY);
    doc.autoTable({
      startY: startY + 8,
      head: [columns],
      body: (rows || []).map((row) => columns.map((column) => formatValue(row?.[column]))),
      styles: { fontSize: 8 },
      headStyles: { fillColor: [13, 110, 253] },
      margin: { left: 40, right: 40 }
    });

    return doc.lastAutoTable?.finalY ? doc.lastAutoTable.finalY + 18 : startY + 22;
  }

  function exportPdf(payload) {
    const { jsPDF } = window.jspdf;
    const doc = new jsPDF({ unit: "pt", format: "a4" });

    doc.setFontSize(16);
    doc.text("Server Monitoring Export", 40, 40);
    doc.setFontSize(10);
    doc.text(`Server: ${formatValue(payload.serverName)}`, 40, 58);
    doc.text(`Period: ${formatValue(payload.period)}`, 40, 72);
    doc.text(`Filter: ${formatValue(payload.filterLabel || "Latest data")}`, 40, 86);
    doc.text(`Exported At: ${new Date().toLocaleString()}`, 40, 100);

    let y = 122;
    y = addPdfTable(doc, "Overview", toOverviewRows(payload), ["metric", "value"], y);
    y = addPdfTable(doc, "Disks", payload?.data?.overview?.disks || [], ["mount_point", "total_gb", "used_gb", "free_gb", "usage_percent"], y);
    y = addPdfTable(doc, "Top Processes", payload?.data?.processes || [], ["process_name", "cpu_percent", "memory_mb", "status"], y);
    y = addPdfTable(doc, "Largest Files", payload?.data?.files || [], ["file_path", "file_size_mb", "modified_at_fs"], y);
    y = addPdfTable(doc, "Active Alerts", payload?.data?.alerts || [], ["severity", "alert_type", "message", "last_seen_at"], y);
    addPdfTable(doc, "Resolved Alerts", payload?.data?.resolvedAlerts || [], ["severity", "alert_type", "message", "resolved_at"], y);

    doc.save(buildExportFilename(payload, "pdf"));
  }

  window.exportDashboardData = function exportDashboardData(format, payload) {
    if (!payload?.data) {
      throw new Error("No dashboard data available to export.");
    }

    if (format === "excel") {
      exportExcel(payload);
      return;
    }

    if (format === "word") {
      exportWord(payload);
      return;
    }

    if (format === "pdf") {
      exportPdf(payload);
      return;
    }

    throw new Error(`Unsupported export format: ${format}`);
  };
})();
