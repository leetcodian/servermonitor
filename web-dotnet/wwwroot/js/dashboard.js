(function () {
  const shell = document.querySelector(".page-shell");
  if (!shell) return;

  const serverName = normalizeServerName(shell.dataset.serverName);
  const apiBaseUrl = new URL(shell.dataset.apiBaseUrl, window.location.origin).toString().replace(/\/+$/, "");
  const autoRefreshIntervalMs = 10000;
  const periods = ["daily", "weekly", "monthly"];
  const liveTimeseriesOptions = { label: "Live", timeseriesPeriod: "live", hours: 1, windowMinutes: 5 };
  const recentSampleTimeseriesOptions = { timeseriesPeriod: "live", hours: 1, windowMinutes: 10 };
  const periodTimeseriesMap = {
    daily: { label: "Daily", timeseriesPeriod: "daily", hours: 24, windowMinutes: 0 },
    weekly: { label: "Weekly", timeseriesPeriod: "weekly", hours: 24, windowMinutes: 0 },
    monthly: { label: "Monthly", timeseriesPeriod: "monthly", hours: 24, windowMinutes: 0 }
  };
  const periodChartRangeMap = {
    daily: { points: 24, bucketMs: 60 * 60 * 1000 },
    weekly: { points: 7, bucketMs: 24 * 60 * 60 * 1000 },
    monthly: { points: 30, bucketMs: 24 * 60 * 60 * 1000 }
  };
  const chartMetricKeys = [
    "cpu_current",
    "cpu_average",
    "memory_usage_percent",
    "load_avg_1m",
    "load_avg_5m",
    "load_avg_15m",
    "inbound_mbps",
    "outbound_mbps",
    "active_connections",
    "disk_read_mb_per_sec",
    "disk_write_mb_per_sec",
    "disk_iops",
    "disk_latency_ms",
    "disk_queue_length"
  ];

  const state = {
    period: "monthly",
    isLiveMode: false,
    appliedRange: { from: "", to: "" },
    ackPendingKey: "",
    charts: {},
    refreshTimer: null,
    exportPayload: null,
    refreshInFlight: false,
    refreshQueued: false
  };

  const ui = {
    periodSelect: document.getElementById("period-select"),
    liveButton: document.getElementById("liveButton"),
    applyFilter: document.getElementById("applyFilter"),
    clearFilter: document.getElementById("clearFilter"),
    fromDate: document.getElementById("fromDate"),
    toDate: document.getElementById("toDate"),
    rangeError: document.getElementById("rangeError"),
    fetchError: document.getElementById("fetchError"),
    exportError: document.getElementById("exportError"),
    filterLabel: document.getElementById("filterLabel"),
    chartsLabel: document.getElementById("chartsLabel"),
    headerState: document.getElementById("headerState"),
    lastSample: document.getElementById("lastSample"),
    refreshRate: document.getElementById("refreshRate"),
    headerMachineName: document.getElementById("headerMachineName"),
    headerServerLabel: document.getElementById("headerServerLabel"),
    serverInfoGrid: document.getElementById("serverInfoGrid"),
    statusGrid: document.getElementById("statusGrid"),
    metricCpuCurrent: document.getElementById("metricCpuCurrent"),
    metricCpuAverage: document.getElementById("metricCpuAverage"),
    metricMemoryUsage: document.getElementById("metricMemoryUsage"),
    metricMemoryUsed: document.getElementById("metricMemoryUsed"),
    metricLoad: document.getElementById("metricLoad"),
    metricLoadCores: document.getElementById("metricLoadCores"),
    metricDiskIo: document.getElementById("metricDiskIo"),
    metricDiskIoSub: document.getElementById("metricDiskIoSub"),
    metricNetwork: document.getElementById("metricNetwork"),
    metricNetworkSub: document.getElementById("metricNetworkSub"),
    metricHardware: document.getElementById("metricHardware"),
    metricHardwareSub: document.getElementById("metricHardwareSub"),
    metricUptime: document.getElementById("metricUptime"),
    metricBoot: document.getElementById("metricBoot"),
    metricTopAlert: document.getElementById("metricTopAlert"),
    metricTopAlertSub: document.getElementById("metricTopAlertSub"),
    diskForecastTable: document.getElementById("diskForecastTable"),
    recentSamplesTable: document.getElementById("recentSamplesTable"),
    processTable: document.getElementById("processTable"),
    servicesTable: document.getElementById("servicesTable"),
    alertsTable: document.getElementById("alertsTable"),
    timelineTable: document.getElementById("timelineTable"),
    filesTable: document.getElementById("filesTable"),
    foldersTable: document.getElementById("foldersTable"),
    resolvedAlertsTable: document.getElementById("resolvedAlertsTable"),
    exportPdfButton: document.getElementById("exportPdfButton"),
    exportWordButton: document.getElementById("exportWordButton"),
    exportExcelButton: document.getElementById("exportExcelButton")
  };

  function numberValue(value) {
    const parsed = Number(value);
    return Number.isFinite(parsed) ? parsed : 0;
  }

  function normalizeServerName(value) {
    const trimmed = (value || "").trim();
    if (!trimmed) return "";

    try {
      return new URL(trimmed).hostname || trimmed;
    } catch {
    }

    try {
      return new URL(`http://${trimmed}`).hostname || trimmed;
    } catch {
      return trimmed;
    }
  }

  function formatDate(value) {
    return value ? new Date(value).toLocaleString([], { year: 'numeric', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit', second: '2-digit' }) : "-";
  }

  function formatTimeWithSeconds(value) {
    return value ? new Date(value).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit' }) : "-";
  }

  function hasActiveRangeFilter() {
    return Boolean(state.appliedRange.from || state.appliedRange.to);
  }

  function formatDuration(minutesValue) {
    const minutes = Math.max(0, Math.round(numberValue(minutesValue)));
    if (minutes < 60) return `${minutes}m`;
    const hours = Math.floor(minutes / 60);
    const rem = minutes % 60;
    if (hours < 24) return `${hours}h ${rem}m`;
    const days = Math.floor(hours / 24);
    return `${days}d ${hours % 24}h`;
  }

  function emptyRow(colSpan) {
    return `<tr><td class="empty-cell" colspan="${colSpan}">No data available for selected range</td></tr>`;
  }

  function buildRangeFilter(fromDate, toDate) {
    const apiParams = {};
    if (fromDate) apiParams.from = new Date(`${fromDate}T00:00:00`).toISOString();
    if (toDate) apiParams.to = new Date(`${toDate}T23:59:59.999`).toISOString();

    if (fromDate && toDate) return { apiParams, label: `${new Date(fromDate).toLocaleDateString()} - ${new Date(toDate).toLocaleDateString()}` };
    if (fromDate) return { apiParams, label: `From ${new Date(fromDate).toLocaleDateString()}` };
    if (toDate) return { apiParams, label: `Up to ${new Date(toDate).toLocaleDateString()}` };
    return { apiParams, label: "Latest data" };
  }

  function resolveTimeseriesOptions() {
    return state.isLiveMode ? liveTimeseriesOptions : (periodTimeseriesMap[state.period] || periodTimeseriesMap.monthly);
  }

  function resolveChartTimeseriesOptions() {
    if (state.isLiveMode) {
      return liveTimeseriesOptions;
    }

    if (hasActiveRangeFilter()) {
      return { label: "Filtered Range", timeseriesPeriod: "daily", hours: 24, windowMinutes: 0 };
    }

    return resolveTimeseriesOptions();
  }

  function deriveServerState(snapshot, alerts) {
    const hasCritical = (alerts || []).some((alert) => String(alert.severity || "").toLowerCase() === "critical");
    const cpu = numberValue(snapshot?.cpu_current);
    const memory = numberValue(snapshot?.memory_usage_percent);
    const packetLoss = numberValue(snapshot?.packet_loss_percent);

    if (hasCritical || cpu >= 92 || memory >= 95 || packetLoss >= 2) {
      return { label: "Critical", tone: "critical", detail: "Immediate operator attention required" };
    }
    if (cpu >= 80 || memory >= 85 || packetLoss >= 1 || (alerts || []).length > 0) {
      return { label: "Degraded", tone: "warning", detail: "Performance variance detected" };
    }
    return { label: "Healthy", tone: "healthy", detail: "All core systems stable" };
  }

  function bucketTimestamp(timestampMs, bucketMs) {
    return Math.floor(timestampMs / bucketMs) * bucketMs;
  }

  function roundMetric(value) {
    return Math.round(numberValue(value) * 100) / 100;
  }

  function parseTimeseriesRows(rows) {
    return (Array.isArray(rows) ? rows : [])
      .map((row) => ({ ...row, __timestamp: new Date(row.captured_at).getTime() }))
      .filter((row) => Number.isFinite(row.__timestamp))
      .sort((a, b) => a.__timestamp - b.__timestamp);
  }

  function stripInternalTimestamp(rows) {
    return rows.map(({ __timestamp, ...row }) => row);
  }

  function aggregateTimeseriesRows(parsedRows, startTimestamp, endTimestamp, bucketMs, includeEmptyBuckets) {
    const buckets = new Map();

    parsedRows.forEach((row) => {
      const bucketKey = bucketTimestamp(row.__timestamp, bucketMs);
      if (bucketKey < startTimestamp || bucketKey > endTimestamp) return;

      if (!buckets.has(bucketKey)) buckets.set(bucketKey, {});
      const bucket = buckets.get(bucketKey);

      chartMetricKeys.forEach((metricKey) => {
        const metricValue = Number(row[metricKey]);
        if (!Number.isFinite(metricValue)) return;
        if (!bucket[metricKey]) bucket[metricKey] = { sum: 0, count: 0 };
        bucket[metricKey].sum += metricValue;
        bucket[metricKey].count += 1;
      });
    });

    const normalized = [];
    for (let timestamp = startTimestamp; timestamp <= endTimestamp; timestamp += bucketMs) {
      if (!includeEmptyBuckets && !buckets.has(timestamp)) continue;

      const bucket = buckets.get(timestamp) || {};
      const point = {
        captured_at: new Date(timestamp).toISOString(),
        hasData: buckets.has(timestamp)
      };

      chartMetricKeys.forEach((metricKey) => {
        const metricBucket = bucket[metricKey];
        point[metricKey] = metricBucket ? roundMetric(metricBucket.sum / metricBucket.count) : null;
      });

      normalized.push(point);
    }

    return normalized;
  }

  function normalizeTimeseriesForPeriod(rows, selectedPeriod) {
    const config = periodChartRangeMap[selectedPeriod] || periodChartRangeMap.monthly;
    const parsedRows = parseTimeseriesRows(rows);

    const endTimestamp = bucketTimestamp(parsedRows.length ? parsedRows[parsedRows.length - 1].__timestamp : Date.now(), config.bucketMs);
    const startTimestamp = endTimestamp - ((config.points - 1) * config.bucketMs);
    return aggregateTimeseriesRows(parsedRows, startTimestamp, endTimestamp, config.bucketMs, true);
  }

  function selectRangeBucketMs(spanMs) {
    if (spanMs <= 6 * 60 * 60 * 1000) return 60 * 1000;
    if (spanMs <= 24 * 60 * 60 * 1000) return 5 * 60 * 1000;
    if (spanMs <= 3 * 24 * 60 * 60 * 1000) return 30 * 60 * 1000;
    if (spanMs <= 7 * 24 * 60 * 60 * 1000) return 2 * 60 * 60 * 1000;
    if (spanMs <= 31 * 24 * 60 * 60 * 1000) return 12 * 60 * 60 * 1000;
    return 24 * 60 * 60 * 1000;
  }

  function normalizeTimeseriesForRange(rows) {
    const parsedRows = parseTimeseriesRows(rows);
    if (!parsedRows.length) {
      return [];
    }

    if (parsedRows.length <= 120) {
      return stripInternalTimestamp(parsedRows);
    }

    const startTimestamp = parsedRows[0].__timestamp;
    const endTimestamp = parsedRows[parsedRows.length - 1].__timestamp;
    const bucketMs = selectRangeBucketMs(endTimestamp - startTimestamp);

    return aggregateTimeseriesRows(
      parsedRows,
      bucketTimestamp(startTimestamp, bucketMs),
      bucketTimestamp(endTimestamp, bucketMs),
      bucketMs,
      true
    );
  }

  function sortTimeseries(rows) {
    return stripInternalTimestamp(parseTimeseriesRows(rows));
  }

  async function requestWithFallback(path, params, fallbackValue) {
    const url = new URL(`${apiBaseUrl}/${path}`);
    Object.entries(params || {}).forEach(([key, value]) => {
      if (value !== undefined && value !== null && value !== "") {
        url.searchParams.set(key, value);
      }
    });

    try {
      const response = await fetch(url);
      if (!response.ok) throw new Error(`${path} failed`);
      return { ok: true, data: await response.json() };
    } catch (error) {
      console.error(`[dashboard-api] ${path} failed`, error);
      return { ok: false, data: fallbackValue, endpoint: `/${path}` };
    }
  }

  async function acknowledgeAlert(dedupeKey, owner) {
    const response = await fetch(`${apiBaseUrl}/alerts/acknowledge`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        serverName,
        dedupeKey,
        owner: owner || "DevOps",
        acknowledgedBy: "dashboard-ui"
      })
    });

    if (!response.ok) {
      throw new Error("Acknowledge failed");
    }
  }

  function renderServerInfo(serverInfo, snapshot) {
    const items = [
      ["OS", `${serverInfo.os_platform || "-"} ${serverInfo.os_release || ""}`.trim()],
      ["CPU", `${Math.round(numberValue(snapshot.cpu_cores))} cores`],
      ["RAM", `${numberValue(snapshot.memory_total_mb).toFixed(2)} MB`],
      ["Hostname", serverInfo.host_name || "-"],
      ["IP", serverInfo.primary_ip || "-"],
      ["Region", serverInfo.region || "-"]
    ];

    ui.serverInfoGrid.innerHTML = items.map(([label, value]) => `
      <div class="server-info-item">
        <span>${label}</span>
        <strong>${value}</strong>
      </div>
    `).join("");
  }

  function renderHeaderIdentity(serverInfo, snapshot) {
    const hostName = serverInfo.host_name || snapshot.host_name || "Unknown machine";
    const osPlatform = `${serverInfo.os_platform || snapshot.os_platform || ""} ${serverInfo.os_release || snapshot.os_release || ""}`.trim();

    ui.headerMachineName.textContent = hostName;
    ui.headerServerLabel.textContent = osPlatform || "Platform unavailable";
  }

  function renderStatusGrid(snapshot, alerts, services, serverState) {
    const indicators = [
      { label: "Server State", value: serverState.label, detail: serverState.detail, tone: serverState.tone },
      { label: "Active Alerts", value: String(alerts.length), detail: alerts.length ? "Open incidents in current range" : "No active incidents", tone: alerts.length ? "warning" : "healthy" },
      { label: "Critical Services", value: `${services.filter((item) => item.running).length}/${services.length}`, detail: "Running / total tracked", tone: services.some((item) => !item.running) ? "critical" : "healthy" },
      { label: "Active Connections", value: String(Math.round(numberValue(snapshot.active_connections))), detail: "Current established TCP sessions", tone: "info" }
    ];

    ui.statusGrid.innerHTML = indicators.map((item) => `
      <article class="status-card">
        <p class="status-label">${item.label}</p>
        <div class="status-value-row"><span class="status-dot state-${item.tone}"></span><strong class="status-value">${item.value}</strong></div>
        <p class="status-detail">${item.detail}</p>
      </article>
    `).join("");
  }

  function renderMetrics(snapshot, reportAlerts, isLoading) {
    ui.metricCpuCurrent.textContent = `${numberValue(snapshot.cpu_current).toFixed(2)}%`;
    ui.metricCpuAverage.textContent = `Average ${numberValue(snapshot.cpu_average).toFixed(2)}%`;
    ui.metricMemoryUsage.textContent = `${numberValue(snapshot.memory_usage_percent).toFixed(2)}%`;
    ui.metricMemoryUsed.textContent = `${numberValue(snapshot.memory_used_mb).toFixed(2)} MB used`;
    ui.metricLoad.textContent = `${numberValue(snapshot.load_avg_1m).toFixed(2)} | ${numberValue(snapshot.load_avg_5m).toFixed(2)} | ${numberValue(snapshot.load_avg_15m).toFixed(2)}`;
    ui.metricLoadCores.textContent = `Cores ${Math.round(numberValue(snapshot.cpu_cores))}`;
    ui.metricDiskIo.textContent = `R ${numberValue(snapshot.read_mb_per_sec).toFixed(2)} | W ${numberValue(snapshot.write_mb_per_sec).toFixed(2)} MB/s`;
    ui.metricDiskIoSub.textContent = `IOPS ${numberValue(snapshot.iops).toFixed(2)} | Lat ${numberValue(snapshot.latency_ms).toFixed(2)} ms`;
    ui.metricNetwork.textContent = `In ${numberValue(snapshot.inbound_mbps).toFixed(2)} | Out ${numberValue(snapshot.outbound_mbps).toFixed(2)} Mbps`;
    ui.metricNetworkSub.textContent = `Loss ${numberValue(snapshot.packet_loss_percent).toFixed(2)}% | Err ${Math.round(numberValue(snapshot.network_errors))}`;
    ui.metricHardware.textContent = `CPU Temp ${numberValue(snapshot.cpu_temperature_c).toFixed(2)} C`;
    ui.metricHardwareSub.textContent = `Fan ${numberValue(snapshot.fan_speed_rpm).toFixed(2)} RPM | Power ${numberValue(snapshot.power_usage_watts).toFixed(2)} W`;
    ui.metricUptime.textContent = `${Math.round(numberValue(snapshot.uptime_seconds) / 3600)} hrs`;
    ui.metricBoot.textContent = `Boot ${snapshot.boot_time || "-"}`;
    ui.metricTopAlert.textContent = reportAlerts[0]?.alert_type ?? "none";
    ui.metricTopAlertSub.textContent = `Count ${reportAlerts[0]?.total ?? 0} | ${isLoading ? "Refreshing..." : "Stable"}`;
  }

  function renderTableBody(element, rows, renderer, colSpan) {
    element.innerHTML = rows.length ? rows.map(renderer).join("") : emptyRow(colSpan);
  }

  function formatChartLabel(value) {
    const date = new Date(value);

    if (state.isLiveMode) {
      return date.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit", second: "2-digit" });
    }

    if (hasActiveRangeFilter()) {
      return [
        date.toLocaleDateString([], { year: "numeric", month: "short", day: "numeric" }),
        date.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit", second: "2-digit" })
      ];
    }

    if (state.period === "daily") {
      return date.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" });
    }

    return date.toLocaleDateString([], { month: "short", day: "numeric" });
  }

  function renderCharts(snapshot, chartTimeseries, disks) {
    const labels = chartTimeseries.map((item) => formatChartLabel(item.captured_at));
    const maxTicksLimit = state.isLiveMode ? 8 : hasActiveRangeFilter() ? 10 : 7;
    const chartDefaults = {
      responsive: true,
      maintainAspectRatio: false,
      interaction: { mode: "index", intersect: false },
      plugins: { legend: { position: "top" } },
      scales: {
        x: {
          ticks: {
            autoSkip: true,
            maxTicksLimit,
            maxRotation: 0,
            minRotation: 0
          }
        }
      }
    };

    updateChart("cpuMemoryChart", "line", {
      labels,
      datasets: [
        { label: "CPU %", data: chartTimeseries.map((item) => item.cpu_current), borderColor: "#0fa7a2", backgroundColor: "rgba(15,167,162,0.18)", fill: true, tension: 0.25 },
        { label: "Memory %", data: chartTimeseries.map((item) => item.memory_usage_percent), borderColor: "#235d72", backgroundColor: "rgba(35,93,114,0.10)", fill: true, tension: 0.25 }
      ]
    }, chartDefaults);

    updateChart("diskUsageChart", "bar", {
      labels: disks.map((item) => item.mount_point),
      datasets: [{ label: "Usage %", data: disks.map((item) => item.usage_percent), backgroundColor: "#1f5f73" }]
    }, {
      ...chartDefaults,
      scales: {
        ...chartDefaults.scales,
        y: {
          min: 0,
          max: 100,
          ticks: {
            callback: (value) => `${value}%`
          }
        }
      }
    });

    updateChart("networkChart", "line", {
      labels,
      datasets: [
        { label: "Inbound Mbps", data: chartTimeseries.map((item) => item.inbound_mbps), borderColor: "#117ea3", tension: 0.25 },
        { label: "Outbound Mbps", data: chartTimeseries.map((item) => item.outbound_mbps), borderColor: "#2f7f9f", tension: 0.25 },
        { label: "Active Connections", data: chartTimeseries.map((item) => item.active_connections), borderColor: "#c47b1e", tension: 0.25 }
      ]
    }, chartDefaults);

    updateChart("diskIoChart", "line", {
      labels,
      datasets: [
        { label: "Read MB/s", data: chartTimeseries.map((item) => item.disk_read_mb_per_sec), borderColor: "#1f5f73", tension: 0.25 },
        { label: "Write MB/s", data: chartTimeseries.map((item) => item.disk_write_mb_per_sec), borderColor: "#e5982f", tension: 0.25 },
        { label: "IOPS", data: chartTimeseries.map((item) => item.disk_iops), borderColor: "#8d6ccf", tension: 0.25 }
      ]
    }, chartDefaults);

    updateChart("loadChart", "line", {
      labels,
      datasets: [
        { label: "Load 1m", data: chartTimeseries.map((item) => item.load_avg_1m), borderColor: "#0fa7a2", tension: 0.25 },
        { label: "Load 5m", data: chartTimeseries.map((item) => item.load_avg_5m), borderColor: "#1f5f73", tension: 0.25 },
        { label: "Load 15m", data: chartTimeseries.map((item) => item.load_avg_15m), borderColor: "#3e7e9f", tension: 0.25 },
        { label: "Core limit", data: chartTimeseries.map(() => Math.max(numberValue(snapshot.cpu_cores), 1)), borderColor: "#cc3f55", borderDash: [6, 6], tension: 0 }
      ]
    }, chartDefaults);
  }

  function updateChart(id, type, data, options) {
    if (state.charts[id]) {
      state.charts[id].destroy();
    }

    const context = document.getElementById(id);
    state.charts[id] = new Chart(context, { type, data, options });
  }

  async function loadDashboard() {
    const timeFilter = buildRangeFilter(state.appliedRange.from, state.appliedRange.to);
    const chartTimeseriesOptions = resolveChartTimeseriesOptions();
    const chartFilter = state.isLiveMode ? {} : timeFilter.apiParams;

    const responses = await Promise.all([
      requestWithFallback("overview", { serverName, ...timeFilter.apiParams }, { serverId: null, serverInfo: {}, snapshot: null, disks: [] }),
      requestWithFallback("timeseries", { serverName, ...chartFilter, period: chartTimeseriesOptions.timeseriesPeriod, hours: chartTimeseriesOptions.hours, windowMinutes: chartTimeseriesOptions.windowMinutes }, []),
      requestWithFallback("timeseries", { serverName, period: recentSampleTimeseriesOptions.timeseriesPeriod, hours: recentSampleTimeseriesOptions.hours, windowMinutes: recentSampleTimeseriesOptions.windowMinutes }, []),
      requestWithFallback("processes/top", { serverName, ...timeFilter.apiParams }, []),
      requestWithFallback("files/largest", { serverName, ...timeFilter.apiParams }, []),
      requestWithFallback("folders/largest", { serverName, ...timeFilter.apiParams }, []),
      requestWithFallback("services/health", { serverName, ...timeFilter.apiParams }, []),
      requestWithFallback("alerts", { serverName, ...timeFilter.apiParams }, []),
      requestWithFallback("alerts/resolved", { serverName, ...timeFilter.apiParams }, []),
      requestWithFallback("events/timeline", { serverName, ...timeFilter.apiParams }, []),
      requestWithFallback("reports/summary", { serverName, ...timeFilter.apiParams, period: state.period }, { metrics: null, diskGrowth: [], diskForecast: [], largestFiles: [], alerts: [] })
    ]);

    const [
      overviewResponse,
      chartTimeseriesResponse,
      recentTimeseriesResponse,
      processesResponse,
      filesResponse,
      foldersResponse,
      servicesResponse,
      alertsResponse,
      resolvedAlertsResponse,
      timelineResponse,
      reportResponse
    ] = responses;

    return {
      overview: overviewResponse.data,
      chartTimeseries: chartTimeseriesResponse.data,
      recentTimeseries: recentTimeseriesResponse.data,
      processes: processesResponse.data,
      files: filesResponse.data,
      folders: foldersResponse.data,
      services: servicesResponse.data,
      alerts: alertsResponse.data,
      resolvedAlerts: resolvedAlertsResponse.data,
      timeline: timelineResponse.data,
      report: reportResponse.data,
      partialFailures: responses.filter((item) => !item.ok).map((item) => item.endpoint)
    };
  }

  async function refreshDashboard() {
    if (state.refreshInFlight) {
      state.refreshQueued = true;
      return;
    }

    state.refreshInFlight = true;
    ui.fetchError.textContent = "";
    ui.exportError.textContent = "";

    try {
      const data = await loadDashboard();
      const timeFilter = buildRangeFilter(state.appliedRange.from, state.appliedRange.to);
      const chartTimeseriesOptions = resolveChartTimeseriesOptions();
      const snapshot = data.overview?.snapshot || {};
      const serverInfo = data.overview?.serverInfo || {};
      const disks = data.overview?.disks || [];
      const alerts = data.alerts || [];
      const services = data.services || [];
      const reportAlerts = data.report?.alerts || [];
      const reportDiskForecast = data.report?.diskForecast || [];

      const chartTimeseries = state.isLiveMode
        ? sortTimeseries(data.chartTimeseries || [])
        : hasActiveRangeFilter()
          ? normalizeTimeseriesForRange(data.chartTimeseries || [])
          : normalizeTimeseriesForPeriod(data.chartTimeseries || [], chartTimeseriesOptions.timeseriesPeriod);

      const serverState = deriveServerState(snapshot, alerts);
      ui.headerState.className = `state-pill state-${serverState.tone}`;
      ui.headerState.textContent = serverState.label;
      ui.lastSample.textContent = `Last Sample: ${snapshot?.captured_at ? formatDate(snapshot.captured_at) : "-"}`;
      ui.refreshRate.textContent = `Auto refresh: ${autoRefreshIntervalMs / 1000}s`;
      ui.filterLabel.textContent = `Filter: ${state.isLiveMode ? `Live realtime window | Other sections: ${timeFilter.label}` : timeFilter.label}`;
      ui.chartsLabel.textContent = `Charts: ${chartTimeseriesOptions.label}`;
      ui.liveButton.classList.toggle("active", state.isLiveMode);

      renderHeaderIdentity(serverInfo, snapshot);
      renderServerInfo(serverInfo, snapshot);
      renderStatusGrid(snapshot, alerts, services, serverState);
      renderMetrics(snapshot, reportAlerts, false);
      renderCharts(snapshot, chartTimeseries, disks);

      renderTableBody(ui.diskForecastTable, reportDiskForecast, (item) => `
        <tr>
          <td>${item.mount_point}</td>
          <td>${numberValue(item.growth_gb_per_day).toFixed(2)}</td>
          <td>${item.days_to_full === null ? "Stable/No growth" : numberValue(item.days_to_full).toFixed(2)}</td>
        </tr>`, 3);

      const recentSamples = sortTimeseries(data.recentTimeseries || []).slice(-10).reverse();
      renderTableBody(ui.recentSamplesTable, recentSamples, (item) => `
        <tr>
          <td>${formatDate(item.captured_at)}</td>
          <td>${numberValue(item.cpu_current).toFixed(2)}</td>
          <td>${numberValue(item.memory_usage_percent).toFixed(2)}</td>
          <td>${numberValue(item.load_avg_1m).toFixed(2)}</td>
          <td>${numberValue(item.inbound_mbps).toFixed(2)}</td>
        </tr>`, 5);

      renderTableBody(ui.processTable, (data.processes || []).slice(0, 5), (item) => `
        <tr>
          <td>${item.process_name}</td>
          <td>${numberValue(item.cpu_percent).toFixed(2)}</td>
          <td>${numberValue(item.memory_mb).toFixed(2)}</td>
          <td>${numberValue(item.memory_percent).toFixed(2)}</td>
          <td>${Math.round(numberValue(item.thread_count))}</td>
          <td>${item.status}</td>
        </tr>`, 6);

      renderTableBody(ui.servicesTable, data.services || [], (item) => `
        <tr>
          <td>${item.display_name || item.service_name}</td>
          <td><span class="service-pill ${item.running ? "running" : "down"}">${item.status}</span></td>
          <td>${item.start_mode || "-"}</td>
        </tr>`, 3);

      renderTableBody(ui.alertsTable, data.alerts || [], (item) => `
        <tr>
          <td><span class="severity-badge severity-${String(item.severity || "").toLowerCase()}">${item.severity}</span></td>
          <td>${item.message}</td>
          <td>${formatDuration(item.duration_minutes)}</td>
          <td>${item.owner || "Unassigned"}</td>
          <td>${item.acknowledged ? "Yes" : "No"}</td>
          <td>${formatDate(item.last_seen_at)}</td>
          <td><button type="button" class="ack-button" data-dedupe-key="${item.dedupe_key}" data-owner="${item.owner || ""}" ${item.acknowledged || state.ackPendingKey === item.dedupe_key ? "disabled" : ""}>${item.acknowledged ? "Acknowledged" : state.ackPendingKey === item.dedupe_key ? "Saving..." : "Acknowledge"}</button></td>
        </tr>`, 7);

      renderTableBody(ui.timelineTable, (data.timeline || []).slice(0, 5), (item) => `
        <tr>
          <td>${formatDate(item.event_time)}</td>
          <td>${item.event_type}</td>
          <td>${item.phase}</td>
          <td>${item.message}</td>
        </tr>`, 4);

      renderTableBody(ui.filesTable, (data.files || []).slice(0, 5), (item) => `
        <tr>
          <td>${item.file_path}</td>
          <td>${numberValue(item.file_size_mb).toFixed(2)}</td>
          <td>${formatDate(item.modified_at_fs)}</td>
        </tr>`, 3);

      renderTableBody(ui.foldersTable, data.folders || [], (item) => `
        <tr>
          <td>${item.folder_path}</td>
          <td>${numberValue(item.size_gb).toFixed(2)}</td>
          <td>${item.file_count}</td>
          <td>${item.large_file_count}</td>
        </tr>`, 4);

      renderTableBody(ui.resolvedAlertsTable, data.resolvedAlerts || [], (item) => `
        <tr>
          <td><span class="severity-badge severity-${String(item.severity || "").toLowerCase()}">${item.severity}</span></td>
          <td>${item.message}</td>
          <td>${formatDuration(item.duration_minutes)}</td>
          <td>${item.owner || "Unassigned"}</td>
          <td>${formatDate(item.resolved_at)}</td>
        </tr>`, 5);

      state.exportPayload = {
        serverName,
        period: state.isLiveMode ? "live" : state.period,
        filterLabel: timeFilter.label,
        data: {
          overview: data.overview,
          timeseries: chartTimeseries,
          processes: data.processes || [],
          files: data.files || [],
          folders: data.folders || [],
          services: data.services || [],
          alerts: data.alerts || [],
          resolvedAlerts: data.resolvedAlerts || [],
          timeline: data.timeline || [],
          report: data.report || {}
        }
      };

      if (data.partialFailures.length) {
        ui.fetchError.textContent = `Some sections failed: ${data.partialFailures.join(", ")}`;
      }

      bindAlertButtons();
    } catch (error) {
      console.error(error);
      ui.fetchError.textContent = "Dashboard data fetch failed. Check API and collector connectivity.";
    } finally {
      state.refreshInFlight = false;

      if (state.refreshQueued) {
        state.refreshQueued = false;
        setTimeout(() => {
          refreshDashboard();
        }, 0);
      }
    }
  }

  function rescheduleRefresh() {
    if (state.refreshTimer) {
      clearInterval(state.refreshTimer);
    }

    state.refreshTimer = setInterval(() => {
      refreshDashboard();
    }, autoRefreshIntervalMs);
  }

  function bindAlertButtons() {
    ui.alertsTable.querySelectorAll("[data-dedupe-key]").forEach((button) => {
      button.addEventListener("click", async () => {
        state.ackPendingKey = button.dataset.dedupeKey;
        try {
          await acknowledgeAlert(button.dataset.dedupeKey, button.dataset.owner);
          await refreshDashboard();
        } catch (error) {
          console.error(error);
          ui.fetchError.textContent = "Acknowledge failed. Please retry.";
        } finally {
          state.ackPendingKey = "";
        }
      });
    });
  }

  ui.periodSelect.addEventListener("change", () => {
    state.period = ui.periodSelect.value;
    state.isLiveMode = false;
    rescheduleRefresh();
    refreshDashboard();
  });

  ui.liveButton.addEventListener("click", () => {
    state.isLiveMode = true;
    rescheduleRefresh();
    refreshDashboard();
  });

  ui.applyFilter.addEventListener("click", () => {
    if (ui.fromDate.value && ui.toDate.value && ui.fromDate.value > ui.toDate.value) {
      ui.rangeError.textContent = "From date must be before To date.";
      return;
    }

    ui.rangeError.textContent = "";
    state.isLiveMode = false;
    state.appliedRange = { from: ui.fromDate.value, to: ui.toDate.value };
    rescheduleRefresh();
    refreshDashboard();
  });

  ui.clearFilter.addEventListener("click", () => {
    ui.rangeError.textContent = "";
    ui.fromDate.value = "";
    ui.toDate.value = "";
    state.isLiveMode = false;
    state.appliedRange = { from: "", to: "" };
    rescheduleRefresh();
    refreshDashboard();
  });

  [ui.exportPdfButton, ui.exportWordButton, ui.exportExcelButton].forEach((button) => {
    button.addEventListener("click", () => {
      ui.exportError.textContent = "";

      try {
        const format = button === ui.exportPdfButton ? "pdf" : button === ui.exportWordButton ? "word" : "excel";
        window.exportDashboardData(format, state.exportPayload);
      } catch (error) {
        console.error(error);
        ui.exportError.textContent = error?.message || "Export failed.";
      }
    });
  });

  rescheduleRefresh();
  refreshDashboard();
})();
