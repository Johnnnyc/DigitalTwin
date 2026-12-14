/* ============================================
   Digital Twin Dashboard v2.0
   ============================================ */

// ============ State ============
const state = {
    devices: [],
    trendChart: null,
    currentPage: 'dashboard',
    connectionState: 'disconnected',
    startTime: Date.now()
};

// ============ DOM refs ============
const $ = (sel) => document.querySelector(sel);
const $$ = (sel) => document.querySelectorAll(sel);

// ============ SignalR ============
const connection = new signalR.HubConnectionBuilder()
    .withUrl('/hub/digitaltwin')
    .withAutomaticReconnect()
    .build();

connection.on('Connected', (connectionId) => {
    setConnectionState('connected');
    console.log('[SignalR] Connected:', connectionId);
});

connection.on('DeviceDataUpdate', (data) => {
    state.devices = data;
    if (state.currentPage === 'dashboard') {
        refreshDashboard();
    }
    if (state.currentPage === 'devices' && scene3D.initialized) {
        update3DDevices();
        if (scene3D.selectedDevice) {
            const device = state.devices.find(d => d.id === scene3D.selectedDevice);
            if (device) {
                showDeviceDetail(device);
            }
        }
    }
});

connection.onreconnecting(() => {
    setConnectionState('reconnecting');
});

connection.onclose(() => {
    setConnectionState('disconnected');
});

async function startConnection() {
    try {
        await connection.start();
    } catch (err) {
        console.error('[SignalR] Connection error:', err);
        setTimeout(startConnection, 5000);
    }
}

// ============ Connection State ============
function setConnectionState(s) {
    state.connectionState = s;
    const badge = $('#connectionBadge');
    const dot = badge.querySelector('.conn-dot');
    const text = badge.querySelector('.conn-text');

    dot.className = 'conn-dot';
    switch (s) {
        case 'connected':
            dot.classList.add('online');
            text.textContent = '已连接';
            break;
        case 'reconnecting':
            dot.classList.add('reconnecting');
            text.textContent = '重连中';
            break;
        default:
            dot.classList.add('offline');
            text.textContent = '已断开';
    }
}

// ============ Navigation ============
$$('.nav-item').forEach(item => {
    item.addEventListener('click', () => {
        const page = item.dataset.page;
        navigateTo(page);
    });
});

function navigateTo(page) {
    state.currentPage = page;

    $$('.nav-item').forEach(i => i.classList.remove('active'));
    $(`.nav-item[data-page="${page}"]`)?.classList.add('active');

    $$('.page').forEach(p => p.classList.remove('active'));
    $(`#page-${page}`)?.classList.add('active');

    const titles = {
        dashboard: '监控大屏',
        devices: '设备管理',
        trends: '设备状态',
        alarms: '报警记录',
        exhaust: '废气处理监控'
    };
    $('#pageTitle').textContent = titles[page] || page;

    if (page === 'dashboard') {
        refreshDashboard();
    }

    closeSidebar();
}

// ============ Sidebar Toggle (Mobile) ============
$('#menuToggle').addEventListener('click', () => {
    const sidebar = $('#sidebar');
    const overlay = $('#overlay');
    if (sidebar.classList.contains('open')) {
        closeSidebar();
    } else {
        sidebar.classList.add('open');
        overlay.classList.add('show');
    }
});

$('#overlay').addEventListener('click', closeSidebar);

function closeSidebar() {
    $('#sidebar').classList.remove('open');
    $('#overlay').classList.remove('show');
}

// ============ Live Clock ============
function updateClock() {
    const now = new Date();
    $('#liveClock').textContent = now.toLocaleTimeString('zh-CN', {
        hour: '2-digit',
        minute: '2-digit',
        second: '2-digit'
    });
}

setInterval(updateClock, 1000);
updateClock();

// ============ System Uptime ============
function updateUptime() {
    const elapsed = Math.floor((Date.now() - state.startTime) / 1000);
    const h = Math.floor(elapsed / 3600);
    const m = Math.floor((elapsed % 3600) / 60);
    const s = elapsed % 60;
    $('#sysUptime').textContent =
        `运行 ${h}h ${String(m).padStart(2, '0')}m ${String(s).padStart(2, '0')}s`;
}

setInterval(updateUptime, 30000);
updateUptime();

// ============ Toast Notifications ============
function showToast(message, type = '') {
    const container = $('#toastContainer');
    const toast = document.createElement('div');
    toast.className = `toast ${type ? 'toast-' + type : ''}`;
    toast.textContent = message;
    container.appendChild(toast);

    setTimeout(() => {
        toast.style.opacity = '0';
        toast.style.transition = 'opacity 0.3s';
        setTimeout(() => toast.remove(), 300);
    }, 3500);
}

// ============ Data Loading ============
async function loadInitialData() {
    try {
        const resp = await fetch('/api/analysis/dashboard');
        const data = await resp.json();
        state.devices = data.devices || [];
        refreshDashboard();
        if (state.currentPage === 'devices' && scene3D.initialized) {
            update3DDevices();
        }
    } catch (err) {
        console.error('Failed to load initial data:', err);
    }
}

// ============ Dashboard Refresh ============
function refreshDashboard() {
    updateStats();
    renderDeviceCards();
    populateDeviceSelectors(state.devices);
    loadAlarms();
}

function updateStats() {
    const devices = state.devices;
    const counts = {
        total: devices.length,
        running: devices.filter(d => d.status === 'Running').length,
        idle: devices.filter(d => d.status === 'Idle').length,
        fault: devices.filter(d => d.status === 'Fault').length,
        offline: devices.filter(d => d.status === 'Offline' || d.status === 'Maintenance').length
    };

    animateNumber('totalDevices', counts.total);
    animateNumber('runningDevices', counts.running);
    animateNumber('idleDevices', counts.idle);
    animateNumber('faultDevices', counts.fault);
    animateNumber('offlineDevices', counts.offline);
}

function animateNumber(id, target) {
    const el = document.getElementById(id);
    if (!el) return;
    const current = parseInt(el.textContent, 10) || 0;
    if (current === target) return;

    const duration = 300;
    const start = performance.now();
    const from = current;

    function step(now) {
        const elapsed = now - start;
        const progress = Math.min(elapsed / duration, 1);
        const eased = 1 - Math.pow(1 - progress, 3);
        el.textContent = Math.round(from + (target - from) * eased);
        if (progress < 1) {
            requestAnimationFrame(step);
        }
    }
    requestAnimationFrame(step);
}

// ============ Device Cards ============
function sortDevices(devices) {
    const weldPattern = /凸焊(\d+)/;
    const weldDevices = [];
    const otherDevices = [];

    devices.forEach(d => {
        const match = (d.name || '').match(weldPattern) || (d.code || '').match(weldPattern );
        if (match) {
            weldDevices.push({ device: d, num: parseInt(match[1], 10) });
        } else {
            otherDevices.push(d);
        }
    });

    weldDevices.sort((a, b) => a.num - b.num);

    return [...weldDevices.map(item => item.device), ...otherDevices];
}

function renderDeviceCards() {
    const grid = $('#deviceGrid');
    const searchTerm = ($('#deviceSearch')?.value || '').toLowerCase();

    let filtered = state.devices;
    if (searchTerm) {
        filtered = state.devices.filter(d =>
            (d.name || '').toLowerCase().includes(searchTerm) ||
            (d.code || '').toLowerCase().includes(searchTerm) ||
            (d.location || '').toLowerCase().includes(searchTerm)
        );
    }

    filtered = sortDevices(filtered);

    $('#deviceCountDisplay').textContent = `${filtered.length} 台设备`;

    if (filtered.length === 0) {
        grid.innerHTML = `
            <div class="empty-state" style="grid-column:1/-1;">
                <div class="empty-icon">
                    <svg width="48" height="48" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5">
                        <rect x="2" y="3" width="20" height="14" rx="2"/><line x1="8" y1="21" x2="16" y2="21"/><line x1="12" y1="17" x2="12" y2="21"/>
                    </svg>
                </div>
                <p>${searchTerm ? '未找到匹配的设备' : '暂无设备数据'}</p>
            </div>`;
        return;
    }

    grid.innerHTML = filtered.map(d => renderDeviceCard(d)).join('');
}

function renderDeviceCard(d) {
    const faultClass = d.status === 'Fault' ? ' status-fault' : '';
    const params = d.parameters || [];
    const hasData = params.some(p => p.currentValue != null);

    const paramOrder = ['班产计数', '总产计数', '更换电极计数', '定位销计数', '焊点计数', '温度', '湿度'];
    const sortedParams = [...params].sort((a, b) => {
        const extractKey = name => {
            for (const key of paramOrder) {
                if (name.includes(key)) return key;
            }
            return name;
        };
        const keyA = extractKey(a.name);
        const keyB = extractKey(b.name);
        const idxA = paramOrder.indexOf(keyA);
        const idxB = paramOrder.indexOf(keyB);
        if (idxA === -1 && idxB === -1) return a.name.localeCompare(b.name);
        if (idxA === -1) return 1;
        if (idxB === -1) return -1;
        return idxA - idxB;
    });

    return `
    <div class="device-card${faultClass}">
        <div class="device-header">
            <div>
                <div class="device-name">${esc(d.name)}</div>
                <div class="device-meta">
                    <span>${esc(d.code)}</span>
                    <span class="meta-dot"></span>
                    <span>${esc(d.location)}</span>
                </div>
            </div>
            <span class="status-badge ${esc(d.status)}">${statusLabel(d.status)}</span>
        </div>
        <div class="param-list">
            ${sortedParams.length === 0 ? '<div class="param-row"><span class="param-value no-data">0</span></div>' :
              sortedParams.map(p => {
                const isAlarm = p.enableAlarm && (p.currentValue < p.minThreshold || p.currentValue > p.maxThreshold);
                const displayValue = p.currentValue != null ? p.currentValue.toFixed(1) + ' ' + esc(p.unit) : '0';
                return `
                <div class="param-row">
                    <span class="param-name">${esc(p.name)}</span>
                    <span class="param-value${isAlarm ? ' alarm' : ''}${p.currentValue == null ? ' no-data' : ''}">
                        ${displayValue}
                    </span>
                </div>`;
            }).join('')}
        </div>
    </div>`;
}

// ============ Device Search ============
let searchDebounce = null;
$('#deviceSearch')?.addEventListener('input', () => {
    clearTimeout(searchDebounce);
    searchDebounce = setTimeout(renderDeviceCards, 200);
});

// ============ Device Selectors ============
function populateDeviceSelectors(data) {
    const trendDevice = $('#trendDevice');
    const trendParam = $('#trendParam');
    if (!trendDevice || !trendParam) return;

    const currentDeviceVal = trendDevice.value;
    const currentParamVal = trendParam.value;

    trendDevice.innerHTML = '<option value="">选择设备...</option>';
    data.forEach(d => {
        trendDevice.innerHTML +=
            `<option value="${d.id}">${esc(d.name)} (${esc(d.code)})</option>`;
    });

    if (currentDeviceVal && [...trendDevice.options].some(o => o.value === currentDeviceVal)) {
        trendDevice.value = currentDeviceVal;
    }

    updateParamSelector();
    if (currentParamVal && [...trendParam.options].some(o => o.value === currentParamVal)) {
        trendParam.value = currentParamVal;
    }

    if (!currentDeviceVal && data.length > 0) {
        trendDevice.value = data[0].id;
        updateParamSelector();
        loadTrendChart();
    }
}

function updateParamSelector() {
    const trendDevice = $('#trendDevice');
    const trendParam = $('#trendParam');
    if (!trendDevice || !trendParam) return;

    const device = state.devices.find(d => d.id === trendDevice.value);
    const currentVal = trendParam.value;

    trendParam.innerHTML = '<option value="">选择参数...</option>';
    if (device && device.parameters) {
        device.parameters.forEach(p => {
            trendParam.innerHTML +=
                `<option value="${esc(p.name)}">${esc(p.name)} (${esc(p.unit)})</option>`;
        });
    }

    if (currentVal && [...trendParam.options].some(o => o.value === currentVal)) {
        trendParam.value = currentVal;
    } else if (device && device.parameters && device.parameters.length > 0) {
        trendParam.value = device.parameters[0].name;
    }
}

$('#trendDevice')?.addEventListener('change', () => {
    updateParamSelector();
    loadTrendChart();
});

$('#trendParam')?.addEventListener('change', loadTrendChart);

$('#refreshTrend')?.addEventListener('click', loadTrendChart);

// ============ Trend Chart ============
async function loadTrendChart() {
    const deviceId = $('#trendDevice')?.value;
    const param = $('#trendParam')?.value;
    if (!deviceId || !param) return;

    try {
        const resp = await fetch(
            `/api/analysis/trend/${deviceId}?parameter=${encodeURIComponent(param)}&hours=24`);
        const data = await resp.json();
        if (data.error) return;

        const labels = data.dataPoints.map(d =>
            new Date(d.timestamp).toLocaleTimeString('zh-CN', { hour: '2-digit', minute: '2-digit' }));
        const values = data.dataPoints.map(d => d.value);

        const ctx = $('#trendChart')?.getContext('2d');
        if (!ctx) return;

        if (state.trendChart) state.trendChart.destroy();

        const unit = data.unit || '';
        const datasets = [
            {
                label: `${data.parameterName} (${unit})`,
                data: values,
                borderColor: '#00d4ff',
                backgroundColor: 'rgba(0, 212, 255, 0.08)',
                fill: true,
                tension: 0.3,
                pointRadius: 0,
                pointHoverRadius: 4,
                pointHoverBackgroundColor: '#00d4ff',
                borderWidth: 2
            }
        ];

        if (data.maxThreshold != null) {
            datasets.push({
                label: '上限阈值',
                data: Array(labels.length).fill(data.maxThreshold),
                borderColor: '#ff5252',
                borderDash: [6, 4],
                pointRadius: 0,
                borderWidth: 1.5
            });
        }

        if (data.minThreshold != null) {
            datasets.push({
                label: '下限阈值',
                data: Array(labels.length).fill(data.minThreshold),
                borderColor: '#ffd740',
                borderDash: [6, 4],
                pointRadius: 0,
                borderWidth: 1.5
            });
        }

        state.trendChart = new Chart(ctx, {
            type: 'line',
            data: { labels, datasets },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                animation: { duration: 400 },
                plugins: {
                    legend: {
                        labels: {
                            color: '#8899b4',
                            font: { size: 11 },
                            usePointStyle: true,
                            pointStyleWidth: 8,
                            padding: 16
                        }
                    },
                    tooltip: {
                        backgroundColor: '#1a2332',
                        borderColor: '#1e2d45',
                        borderWidth: 1,
                        titleColor: '#e8edf3',
                        bodyColor: '#8899b4',
                        padding: 10,
                        cornerRadius: 6
                    }
                },
                scales: {
                    x: {
                        ticks: { color: '#556680', font: { size: 10 }, maxTicksLimit: 8 },
                        grid: { color: 'rgba(30,45,69,0.5)' }
                    },
                    y: {
                        ticks: { color: '#556680', font: { size: 10 } },
                        grid: { color: 'rgba(30,45,69,0.5)' }
                    }
                },
                interaction: {
                    intersect: false,
                    mode: 'index'
                }
            }
        });
    } catch (err) {
        console.error('Failed to load trend:', err);
    }
}

// ============ Alarms ============
async function loadAlarms() {
    try {
        const resp = await fetch('/api/analysis/alarms?hours=24');
        const alarms = await resp.json();
        const list = $('#alarmList');
        const countBadge = $('#alarmCount');
        if (!list || !countBadge) return;

        const count = alarms ? alarms.length : 0;
        countBadge.textContent = count;
        countBadge.style.display = count > 0 ? '' : 'none';

        if (!alarms || alarms.length === 0) {
            list.innerHTML = `
                <div class="empty-state">
                    <div class="empty-icon">
                        <svg width="36" height="36" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5">
                            <path d="M22 12h-4l-3 9L9 3l-3 9H2"/>
                        </svg>
                    </div>
                    <p>无报警记录</p>
                </div>`;
            return;
        }

        list.innerHTML = alarms.slice(0, 30).map(a => `
            <div class="alarm-item">
                <span class="alarm-time">${new Date(a.timestamp).toLocaleString('zh-CN')}</span>
                <span class="alarm-device">${esc(a.deviceName)}</span>
                <span class="alarm-detail">
                    ${esc(a.parameterName)}: ${a.value != null ? a.value.toFixed(1) : '--'} ${esc(a.unit)}
                    (阈值: ${a.minThreshold}~${a.maxThreshold})
                </span>
            </div>
        `).join('');
    } catch (err) {
        console.error('Failed to load alarms:', err);
    }
}

// ============ Equipment Status Page ============
let hengliangData = [];
let hengliangRefreshTimer = null;
let hengliangStatsChart = null;
let hengliangLoading = false;

let qiaokeData = [];
let qiaokeRefreshTimer = null;
let qiaokeStatsChart = null;
let qiaokeLoading = false;

async function fetchHengliangData() {
    if (hengliangLoading) return;
    hengliangLoading = true;
    try {
        const res = await fetch('/api/sensormask/hengliang');
        if (res.ok) {
            hengliangData = await res.json();
            renderStationsArea();
            renderHengliangStats();
            renderMaskScrollList();
        }
    } catch (e) {
        console.warn('获取横梁线数据失败，使用模拟数据', e);
        hengliangData = generateMockHengliangData();
        renderStationsArea();
        renderHengliangStats();
        renderMaskScrollList();
    } finally {
        hengliangLoading = false;
    }
}

function generateMockHengliangData() {
    const data = [];
    const maskedStations = [3, 6, 10, 14, 19];
    const now = new Date();
    for (let i = 1; i <= 20; i++) {
        const isMasked = maskedStations.includes(i);
        const isOnline = i !== 13;
        data.push({
            stationId: i,
            position: i,
            stationName: `横梁${i}单元`,
            masked: isMasked,
            online: isOnline,
            maskStartTime: isMasked ? new Date(now.getTime() - Math.random() * 3600000 * 2).toISOString() : null,
            maskDurationText: isMasked ? generateMockDuration() : null
        });
    }
    return data;
}

function generateMockDuration() {
    const minutes = Math.floor(Math.random() * 120) + 1;
    if (minutes < 60) return `${minutes}分钟`;
    const hours = Math.floor(minutes / 60);
    const mins = minutes % 60;
    return mins > 0 ? `${hours}小时${mins}分钟` : `${hours}小时`;
}

function renderStationsArea() {
    const container = $('#hengliangStationsArea');
    if (!container) return;

    const sortedStations = [...hengliangData].sort((a, b) => a.stationId - b.stationId);
    const total = sortedStations.length;

    // 动态计算每行列数：12/11/10台 → 2行（每行ceil(total/2)列），否则1行
    const colsPerRow = total >= 10 ? Math.ceil(total / 2) : total;
    const rows = [];
    for (let i = 0; i < total; i += colsPerRow) {
        rows.push(sortedStations.slice(i, i + colsPerRow));
    }

    const renderRow = (stations, cols) => {
        return `<div class="stations-row-grid" style="grid-template-columns:repeat(${cols},1fr);">` + stations.map(station => {
            let statusText;
            if (!station.online) {
                statusText = '离线';
            } else if (station.masked) {
                statusText = '已屏蔽';
            } else {
                statusText = '正常';
            }
            const name = `横梁${station.stationId}号站`;
            return `
                <div class="station-grid-item ${!station.online ? 'offline' : station.masked ? 'masked' : 'normal'}" 
                     title="${name} - ${statusText}">
                    <span class="station-grid-number">${station.stationId}</span>
                    <span class="station-grid-name">${esc(name)}</span>
                </div>
            `;
        }).join('') + `</div>`;
    };

    container.innerHTML = rows.map(row => renderRow(row, colsPerRow)).join('');
}

function renderStatusBar() {
    const container = $('#hengliangStatusBar');
    if (!container) return;

    const sortedStations = [...hengliangData].sort((a, b) => a.stationId - b.stationId);

    container.innerHTML = sortedStations.map(station => {
        let statusClass;
        if (!station.online) {
            statusClass = 'offline';
        } else if (station.masked) {
            statusClass = 'masked';
        } else {
            statusClass = 'normal';
        }
        const name = station.stationName || `单元${station.stationId}`;
        return `
            <div class="status-bar-item ${statusClass}" title="${name} - ${statusClass === 'normal' ? '正常' : statusClass === 'masked' ? '已屏蔽' : '离线'}">
                <span class="dot"></span>
                <span class="name">${esc(name)}</span>
            </div>
        `;
    }).join('');
}

function renderHengliangStats() {
    const canvas = $('#hengliangStatsChart');
    if (!canvas) return;

    const total = hengliangData.length;
    const onlineCount = hengliangData.filter(s => s.online).length;
    const onlineRate = total > 0 ? ((onlineCount / total) * 100).toFixed(1) : 0;
    const maskedCount = hengliangData.filter(s => s.masked && s.online).length;
    const maskedRate = onlineCount > 0 ? ((maskedCount / onlineCount) * 100).toFixed(1) : 0;

    const ctx = canvas.getContext('2d');
    if (!hengliangStatsChart) {
        hengliangStatsChart = new Chart(ctx, {
            type: 'bar',
            data: {
                labels: ['在线台数', '在线率', '屏蔽台数', '屏蔽率'],
                datasets: [{
                    label: '设备状态',
                    data: [onlineCount, parseFloat(onlineRate), maskedCount, parseFloat(maskedRate)],
                    backgroundColor: [
                        'rgba(0, 230, 118, 0.7)',
                        'rgba(0, 212, 255, 0.7)',
                        'rgba(255, 82, 82, 0.7)',
                        'rgba(255, 215, 64, 0.7)'
                    ],
                    borderColor: [
                        'rgba(0, 230, 118, 1)',
                        'rgba(0, 212, 255, 1)',
                        'rgba(255, 82, 82, 1)',
                        'rgba(255, 215, 64, 1)'
                    ],
                    borderWidth: 1,
                    borderRadius: 6
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                animation: {
                    duration: 300
                },
                plugins: {
                    legend: {
                        display: false
                    },
                    tooltip: {
                        backgroundColor: 'rgba(15, 23, 42, 0.95)',
                        titleColor: '#e8edf3',
                        bodyColor: '#8899b4',
                        borderColor: '#1e2d45',
                        borderWidth: 1,
                        callbacks: {
                            label: function(context) {
                                const label = context.label;
                                const value = context.parsed.y;
                                if (label.includes('率')) {
                                    return `${label}: ${value}%`;
                                }
                                return `${label}: ${value}台`;
                            }
                        }
                    }
                },
                animation: {
                    duration: 300
                },
                layout: {
                    padding: {
                        top: 20
                    }
                },
                plugins: [{
                    id: 'valueLabels',
                    afterDraw: function(chart) {
                        const ctx = chart.ctx;
                        const dataset = chart.data.datasets[0];
                        const meta = chart.getDatasetMeta(0);

                        ctx.save();
                        ctx.textAlign = 'center';
                        ctx.textBaseline = 'bottom';
                        ctx.font = 'bold 13px -apple-system, BlinkMacSystemFont, sans-serif';
                        ctx.fillStyle = '#e8edf3';

                        meta.data.forEach((bar, index) => {
                            const value = dataset.data[index];
                            const label = chart.data.labels[index];
                            const displayValue = label.includes('率') ? value + '%' : value + '台';
                            ctx.fillText(displayValue, bar.x, bar.y - 4);
                        });

                        ctx.restore();
                    }
                }],
                scales: {
                    x: {
                        ticks: {
                            color: '#8899b4',
                            font: { size: 12 }
                        },
                        grid: {
                            color: 'rgba(30, 45, 69, 0.5)'
                        }
                    },
                    y: {
                        beginAtZero: true,
                        ticks: {
                            color: '#8899b4',
                            font: { size: 12 }
                        },
                        grid: {
                            color: 'rgba(30, 45, 69, 0.5)'
                        }
                    }
                }
            }
        });
    } else {
        hengliangStatsChart.data.datasets[0].data = [onlineCount, parseFloat(onlineRate), maskedCount, parseFloat(maskedRate)];
        hengliangStatsChart.update('none');
    }
}

function renderMaskScrollList() {
    const container = $('#maskScrollList');
    if (!container) return;

    const maskedStations = hengliangData.filter(s => s.masked && s.online);

    if (maskedStations.length === 0) {
        container.innerHTML = `
            <div class="mask-empty">
                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5">
                    <circle cx="12" cy="12" r="10"/>
                    <line x1="12" y1="8" x2="12" y2="12"/>
                    <line x1="12" y1="16" x2="12.01" y2="16"/>
                </svg>
                <span>暂无屏蔽记录</span>
            </div>
        `;
        return;
    }

    const formatTime = (isoStr) => {
        if (!isoStr) return '--';
        const d = new Date(isoStr);
        const pad = n => String(n).padStart(2, '0');
        return `${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
    };

    const items = maskedStations.map(s => `
        <div class="mask-scroll-item">
            <div class="mask-item-icon">
                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                    <circle cx="12" cy="12" r="3"/>
                    <path d="M12 1v4M12 19v4M4.22 4.22l2.83 2.83M16.95 16.95l2.83 2.83M1 12h4M19 12h4M4.22 19.78l2.83-2.83M16.95 7.05l2.83-2.83"/>
                </svg>
            </div>
            <div class="mask-item-info">
                <div class="mask-item-station">${esc(s.stationName || `单元${s.stationId}`)}</div>
                <div class="mask-item-time">屏蔽开始: ${formatTime(s.maskStartTime)}</div>
            </div>
            <div class="mask-item-duration">${s.maskDurationText || '--'}</div>
        </div>
    `).join('');

    const duplicatedItems = items + items;

    container.innerHTML = `
        <div class="mask-scroll-inner">
            ${duplicatedItems}
        </div>
    `;
}

// ============ Qiaoke (桥壳) Functions ============
async function fetchQiaokeData() {
    if (qiaokeLoading) return;
    qiaokeLoading = true;
    try {
        const res = await fetch('/api/sensormask/qiaoke');
        if (res.ok) {
            qiaokeData = await res.json();
            if (!qiaokeData || qiaokeData.length === 0) {
                qiaokeData = generateMockQiaokeData();
            }
            renderQiaokeStations();
            renderQiaokeStats();
            renderQiaokeMaskList();
        }
    } catch (e) {
        console.warn('获取桥壳线数据失败，使用模拟数据', e);
        qiaokeData = generateMockQiaokeData();
        renderQiaokeStations();
        renderQiaokeStats();
        renderQiaokeMaskList();
    } finally {
        qiaokeLoading = false;
    }
}

function generateMockQiaokeData() {
    const data = [];
    const maskedStations = [2, 5, 9, 14, 18, 23, 27];
    const now = new Date();
    const lineNames = ['A', 'A', 'A', 'A', 'A', 'A', 'A', 'A', 'A', 'A',
                       'B', 'B', 'B', 'B', 'B', 'B', 'B', 'B', 'B', 'B',
                       'C', 'C', 'C', 'C', 'C', 'C', 'C', 'C', 'C', 'C'];
    const total = lineNames.length;
    for (let i = 1; i <= total; i++) {
        const isMasked = maskedStations.includes(i);
        const isOnline = i !== 15 && i !== 22;
        const lineName = lineNames[i - 1];
        data.push({
            stationId: i,
            position: i,
            stationName: `桥壳${lineName}线${i}单元`,
            masked: isMasked,
            online: isOnline,
            maskStartTime: isMasked ? new Date(now.getTime() - Math.random() * 3600000 * 2).toISOString() : null,
            maskDurationText: isMasked ? generateMockDuration() : null,
            lineName: lineName
        });
    }
    return data;
}

function renderQiaokeStations() {
    const container = $('#qiaokeStationsArea');
    if (!container) return;

    const sortedStations = [...qiaokeData].sort((a, b) => a.stationId - b.stationId);
    const lineA = sortedStations.filter(s => s.lineName === 'A');
    const lineB = sortedStations.filter(s => s.lineName === 'B');
    const lineC = sortedStations.filter(s => s.lineName === 'C');

    const renderLine = (label, stations) => {
        return `
            <div class="qiaoke-line-row">
                <div class="qiaoke-line-label">${label}线</div>
                <div class="qiaoke-stations-row">
                    ${stations.map(station => {
                        let statusClass;
                        if (!station.online) {
                            statusClass = 'offline';
                        } else if (station.masked) {
                            statusClass = 'masked';
                        } else {
                            statusClass = 'normal';
                        }
                        const name = station.stationName || `桥壳${label}${station.stationId}单元`;
                        return `
                            <div class="qiaoke-station-item ${statusClass}"
                                 title="${name} - ${statusClass === 'normal' ? '正常' : statusClass === 'masked' ? '已屏蔽' : '离线'}">
                                <span class="qiaoke-station-number">${station.stationId}</span>
                                <span class="qiaoke-station-name">${esc(name)}</span>
                            </div>
                        `;
                    }).join('')}
                </div>
            </div>
        `;
    };

    container.innerHTML = renderLine('A', lineA) + renderLine('B', lineB) + renderLine('C', lineC);
}

function renderQiaokeStats() {
    const canvas = $('#qiaokeStatsChart');
    if (!canvas) return;

    const total = qiaokeData.length;
    const onlineCount = qiaokeData.filter(s => s.online).length;
    const onlineRate = total > 0 ? ((onlineCount / total) * 100).toFixed(1) : 0;
    const maskedCount = qiaokeData.filter(s => s.masked && s.online).length;
    const maskedRate = onlineCount > 0 ? ((maskedCount / onlineCount) * 100).toFixed(1) : 0;

    const ctx = canvas.getContext('2d');
    if (!qiaokeStatsChart) {
        qiaokeStatsChart = new Chart(ctx, {
            type: 'bar',
            data: {
                labels: ['在线台数', '在线率', '屏蔽台数', '屏蔽率'],
                datasets: [{
                    label: '设备状态',
                    data: [onlineCount, parseFloat(onlineRate), maskedCount, parseFloat(maskedRate)],
                    backgroundColor: [
                        'rgba(0, 230, 118, 0.7)',
                        'rgba(0, 212, 255, 0.7)',
                        'rgba(255, 82, 82, 0.7)',
                        'rgba(255, 215, 64, 0.7)'
                    ],
                    borderColor: [
                        'rgba(0, 230, 118, 1)',
                        'rgba(0, 212, 255, 1)',
                        'rgba(255, 82, 82, 1)',
                        'rgba(255, 215, 64, 1)'
                    ],
                    borderWidth: 1,
                    borderRadius: 6
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                animation: {
                    duration: 300
                },
                plugins: {
                    legend: {
                        display: false
                    },
                    tooltip: {
                        backgroundColor: 'rgba(15, 23, 42, 0.95)',
                        titleColor: '#e8edf3',
                        bodyColor: '#8899b4',
                        borderColor: '#1e2d45',
                        borderWidth: 1,
                        callbacks: {
                            label: function(context) {
                                const label = context.label;
                                const value = context.parsed.y;
                                if (label.includes('率')) {
                                    return `${label}: ${value}%`;
                                }
                                return `${label}: ${value}台`;
                            }
                        }
                    }
                },
                layout: {
                    padding: {
                        top: 20
                    }
                },
                plugins: [{
                    id: 'qiaokeValueLabels',
                    afterDraw: function(chart) {
                        const ctx = chart.ctx;
                        const dataset = chart.data.datasets[0];
                        const meta = chart.getDatasetMeta(0);

                        ctx.save();
                        ctx.textAlign = 'center';
                        ctx.textBaseline = 'bottom';
                        ctx.font = 'bold 13px -apple-system, BlinkMacSystemFont, sans-serif';
                        ctx.fillStyle = '#e8edf3';

                        meta.data.forEach((bar, index) => {
                            const value = dataset.data[index];
                            const label = chart.data.labels[index];
                            const displayValue = label.includes('率') ? value + '%' : value + '台';
                            ctx.fillText(displayValue, bar.x, bar.y - 4);
                        });

                        ctx.restore();
                    }
                }],
                scales: {
                    x: {
                        ticks: {
                            color: '#8899b4',
                            font: { size: 12 }
                        },
                        grid: {
                            color: 'rgba(30, 45, 69, 0.5)'
                        }
                    },
                    y: {
                        beginAtZero: true,
                        ticks: {
                            color: '#8899b4',
                            font: { size: 12 }
                        },
                        grid: {
                            color: 'rgba(30, 45, 69, 0.5)'
                        }
                    }
                }
            }
        });
    } else {
        qiaokeStatsChart.data.datasets[0].data = [onlineCount, parseFloat(onlineRate), maskedCount, parseFloat(maskedRate)];
        qiaokeStatsChart.update('none');
    }
}

function renderQiaokeMaskList() {
    const container = $('#qiaokeMaskScrollList');
    if (!container) return;

    const maskedStations = qiaokeData.filter(s => s.masked && s.online);

    if (maskedStations.length === 0) {
        container.innerHTML = `
            <div class="mask-empty">
                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5">
                    <circle cx="12" cy="12" r="10"/>
                    <line x1="12" y1="8" x2="12" y2="12"/>
                    <line x1="12" y1="16" x2="12.01" y2="16"/>
                </svg>
                <span>暂无屏蔽记录</span>
            </div>
        `;
        return;
    }

    const formatTime = (isoStr) => {
        if (!isoStr) return '--';
        const d = new Date(isoStr);
        const pad = n => String(n).padStart(2, '0');
        return `${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
    };

    const items = maskedStations.map(s => `
        <div class="mask-scroll-item">
            <div class="mask-item-icon">
                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                    <circle cx="12" cy="12" r="3"/>
                    <path d="M12 1v4M12 19v4M4.22 4.22l2.83 2.83M16.95 16.95l2.83 2.83M1 12h4M19 12h4M4.22 19.78l2.83-2.83M16.95 7.05l2.83-2.83"/>
                </svg>
            </div>
            <div class="mask-item-info">
                <div class="mask-item-station">${esc(s.stationName || `单元${s.stationId}`)} <span style="color:var(--accent);">[${s.lineName || ''}线]</span></div>
                <div class="mask-item-time">屏蔽开始: ${formatTime(s.maskStartTime)}</div>
            </div>
            <div class="mask-item-duration">${s.maskDurationText || '--'}</div>
        </div>
    `).join('');

    const duplicatedItems = items + items;

    container.innerHTML = `
        <div class="mask-scroll-inner">
            ${duplicatedItems}
        </div>
    `;
}

function initEquipmentStatusPage() {
    $$('.equip-tab').forEach(tab => {
        tab.addEventListener('click', () => {
            const targetTab = tab.dataset.equipTab;
            $$('.equip-tab').forEach(t => t.classList.remove('active'));
            tab.classList.add('active');
            $$('.equip-tab-content').forEach(c => c.classList.remove('active'));
            $(`#equip-tab-${targetTab}`)?.classList.add('active');
        });
    });

    $$('.line-btn').forEach(btn => {
        btn.addEventListener('click', () => {
            const targetLine = btn.dataset.line;
            $$('.line-btn').forEach(b => b.classList.remove('active'));
            btn.classList.add('active');
            $$('.line-content').forEach(c => c.classList.remove('active'));
            $(`#line-content-${targetLine}`)?.classList.add('active');

            if (targetLine === 'hengliang') {
                fetchHengliangData();
                if (hengliangRefreshTimer) clearInterval(hengliangRefreshTimer);
                hengliangRefreshTimer = setInterval(fetchHengliangData, 3000);
            } else if (targetLine === 'qiaoke') {
                fetchQiaokeData();
                if (qiaokeRefreshTimer) clearInterval(qiaokeRefreshTimer);
                qiaokeRefreshTimer = setInterval(fetchQiaokeData, 3000);
            } else {
                if (hengliangRefreshTimer) {
                    clearInterval(hengliangRefreshTimer);
                    hengliangRefreshTimer = null;
                }
                if (qiaokeRefreshTimer) {
                    clearInterval(qiaokeRefreshTimer);
                    qiaokeRefreshTimer = null;
                }
            }
        });
    });

    fetchHengliangData();
    hengliangRefreshTimer = setInterval(fetchHengliangData, 3000);
}

// ============ Theme Toggle (placeholder) ============
$('#themeToggle')?.addEventListener('click', () => {
    showToast('主题切换功能即将上线', '');
});

// ============ Fullscreen Toggle ============
$('#fullscreenToggle')?.addEventListener('click', toggleFullscreen);

// ============ Utilities ============
function statusLabel(status) {
    const map = {
        'Running': '运行中',
        'Idle': '待机',
        'Fault': '故障',
        'Offline': '离线',
        'Maintenance': '维护中'
    };
    return map[status] || status;
}

function esc(str) {
    if (!str) return '';
    return str.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

// ============ Trend Auto-refresh ============
setInterval(() => {
    if (state.currentPage === 'dashboard' && state.trendChart && $('#trendDevice')?.value) {
        loadTrendChart();
    }
}, 15000);

// ============ Keyboard Shortcuts ============
document.addEventListener('keydown', (e) => {
    if (e.target.tagName === 'INPUT' || e.target.tagName === 'SELECT') return;

    switch (e.key) {
        case '1':
            navigateTo('dashboard');
            break;
        case '2':
            navigateTo('devices');
            break;
        case '3':
            navigateTo('trends');
            break;
        case '4':
            navigateTo('alarms');
            break;
        case '5':
            navigateTo('exhaust');
            break;
        case 'F11':
            e.preventDefault();
            toggleFullscreen();
            break;
        case 'Escape':
            closeSidebar();
            break;
        case '/':
            e.preventDefault();
            $('#deviceSearch')?.focus();
            break;
    }
});

// ============ Fullscreen ============
function toggleFullscreen() {
    if (!document.fullscreenElement && !document.webkitFullscreenElement) {
        const el = document.documentElement;
        if (el.requestFullscreen) {
            el.requestFullscreen().catch(() => {});
        } else if (el.webkitRequestFullscreen) {
            el.webkitRequestFullscreen();
        }
    } else {
        if (document.exitFullscreen) {
            document.exitFullscreen();
        } else if (document.webkitExitFullscreen) {
            document.webkitExitFullscreen();
        }
    }
}

document.addEventListener('click', function enterFullscreenOnce() {
    if (!document.fullscreenElement && !document.webkitFullscreenElement) {
        const el = document.documentElement;
        if (el.requestFullscreen) {
            el.requestFullscreen().catch(() => {});
        } else if (el.webkitRequestFullscreen) {
            el.webkitRequestFullscreen();
        }
    }
    document.removeEventListener('click', enterFullscreenOnce);
}, { once: false });

// ============ Startup ============
startConnection();
loadInitialData();
initEquipmentStatusPage();

// ============ 3D Scene ============
const scene3D = {
    scene: null,
    camera: null,
    renderer: null,
    controls: null,
    deviceMeshes: [],
    selectedDevice: null,
    raycaster: null,
    mouse: null,
    animationId: null,
    initialized: false,
    modelCache: {},
    modelsLoaded: false,
    loader: null,
    preloadPromise: null
};

preloadModelsInBackground();

function preloadModelsInBackground() {
    if (!scene3D.loader) {
        scene3D.loader = new THREE.GLTFLoader();
    }
    scene3D.preloadPromise = new Promise((resolve) => {
        const weldPath = '/models/weld.glb';
        const deviceTypes = ['数控机床', '注塑机', '空压机', '传送带', '焊接机器人', '温湿度传感器', '焊接工位', '凸焊机', 'default'];

        scene3D.loader.load(
            weldPath,
            (gltf) => {
                const baseScene = gltf.scene;
                deviceTypes.forEach(type => {
                    scene3D.modelCache[type] = baseScene.clone(true);
                });
                scene3D.modelsLoaded = true;
                console.log('[3D] 模型后台预加载完成');
                resolve();
            },
            (xhr) => {
                if (xhr.lengthComputable) {
                    console.log(`[3D] 模型加载中: ${(xhr.loaded / xhr.total * 100).toFixed(1)}%`);
                }
            },
            (err) => {
                console.error('[3D] 模型加载失败，但继续运行', err);
                scene3D.modelsLoaded = true;
                resolve();
            }
        );
    });
}

function getModelPath(deviceType) {
    // 当前项目仅提供 weld.glb 模型，所有设备类型统一使用
    const modelMap = {
        '数控机床': '/models/weld.glb',
        '注塑机': '/models/weld.glb',
        '空压机': '/models/weld.glb',
        '传送带': '/models/weld.glb',
        '焊接机器人': '/models/weld.glb',
        '焊接工位': '/models/weld.glb',
        '凸焊机': '/models/weld.glb',
        '温湿度传感器': '/models/weld.glb',
        'default': '/models/weld.glb'
    };
    return modelMap[deviceType] || modelMap['default'];
}

function preloadModels() {
    return new Promise((resolve, reject) => {
        if (!scene3D.loader) {
            scene3D.loader = new THREE.GLTFLoader();
        }

        const weldPath = '/models/weld.glb';
        const deviceTypes = ['数控机床', '注塑机', '空压机', '传送带', '焊接机器人', '温湿度传感器', '焊接工位', '凸焊机', 'default'];

        // 先加载一次 weld 模型，然后缓存给所有类型使用，避免重复下载
        scene3D.loader.load(
            weldPath,
            (gltf) => {
                const baseScene = gltf.scene;
                deviceTypes.forEach(type => {
                    scene3D.modelCache[type] = baseScene.clone(true);
                });
                scene3D.modelsLoaded = true;
                console.log('[3D] weld.glb loaded successfully, cached for all device types');
                resolve();
            },
            (xhr) => {
                if (xhr.lengthComputable) {
                    const percent = (xhr.loaded / xhr.total * 100).toFixed(1);
                    console.log(`[3D] Loading weld.glb: ${percent}%`);
                }
            },
            (err) => {
                console.error('[3D] Failed to load weld.glb', err);
                scene3D.modelCache = {};
                deviceTypes.forEach(type => scene3D.modelCache[type] = null);
                scene3D.modelsLoaded = true;
                resolve();
            }
        );
    });
}

function applyDeviceColor(model, color) {
    // 保留 glb 模型的原始材质颜色，不再覆盖
    // 只设置 mesh 的阴影属性，颜色标识由顶部 glow 发光球和底座承担
    if (!model) return;
    model.traverse(child => {
        if (child.isMesh) {
            child.castShadow = true;
            child.receiveShadow = true;
        }
    });
}

function init3DScene() {
    if (scene3D.initialized) return;

    const canvas = document.getElementById('scene3d');
    if (!canvas) return;

    scene3D.scene = new THREE.Scene();
    scene3D.scene.background = new THREE.Color(0x0b1120);
    scene3D.scene.fog = new THREE.Fog(0x0b1120, 20, 50);

    const container = canvas.parentElement;
    const width = container.clientWidth;
    const height = container.clientHeight;

    scene3D.camera = new THREE.PerspectiveCamera(60, width / height, 0.1, 1000);
    scene3D.camera.position.set(12, 8, 12);
    scene3D.camera.lookAt(0, 0, 0);

    scene3D.renderer = new THREE.WebGLRenderer({
        canvas: canvas,
        antialias: true,
        alpha: true
    });
    scene3D.renderer.setSize(width, height);
    scene3D.renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
    scene3D.renderer.shadowMap.enabled = true;
    scene3D.renderer.shadowMap.type = THREE.PCFSoftShadowMap;

    scene3D.controls = new THREE.OrbitControls(scene3D.camera, scene3D.renderer.domElement);
    scene3D.controls.enableDamping = true;
    scene3D.controls.dampingFactor = 0.05;
    scene3D.controls.maxDistance = 30;
    scene3D.controls.minDistance = 3;
    scene3D.controls.maxPolarAngle = Math.PI / 2.1;

    scene3D.raycaster = new THREE.Raycaster();
    scene3D.mouse = new THREE.Vector2();

    setupLighting();
    createFloor();
    createGrid();

    canvas.addEventListener('click', onDeviceClick);
    canvas.addEventListener('mousemove', onDeviceHover);
    window.addEventListener('resize', onResize3D);

    scene3D.initialized = true;
    animate3D();

    update3DDevices();

    if (scene3D.preloadPromise) {
        scene3D.preloadPromise.then(() => {
            update3DDevices();
        });
    } else {
        if (!scene3D.modelsLoaded) {
            preloadModelsInBackground();
            scene3D.preloadPromise.then(() => {
                update3DDevices();
            });
        }
    }

    setTimeout(() => {
        if (!scene3D.modelsLoaded) {
            update3DDevices();
        }
    }, 8000);
}

function setupLighting() {
    const ambientLight = new THREE.AmbientLight(0xffffff, 1.8);
    scene3D.scene.add(ambientLight);

    const mainLight = new THREE.DirectionalLight(0xffffff, 1.5);
    mainLight.position.set(10, 15, 10);
    mainLight.castShadow = true;
    mainLight.shadow.mapSize.width = 2048;
    mainLight.shadow.mapSize.height = 2048;
    mainLight.shadow.camera.near = 0.5;
    mainLight.shadow.camera.far = 50;
    mainLight.shadow.camera.left = -15;
    mainLight.shadow.camera.right = 15;
    mainLight.shadow.camera.top = 15;
    mainLight.shadow.camera.bottom = -15;
    scene3D.scene.add(mainLight);

    const fillLight = new THREE.DirectionalLight(0xffffff, 0.8);
    fillLight.position.set(-10, 5, -10);
    scene3D.scene.add(fillLight);

    const rimLight = new THREE.PointLight(0xffffff, 0.8, 20);
    rimLight.position.set(0, 3, -8);
    scene3D.scene.add(rimLight);

    const bottomLight = new THREE.PointLight(0xffffff, 0.5, 15);
    bottomLight.position.set(0, -3, 0);
    scene3D.scene.add(bottomLight);
}

function createFloor() {
    const floorGeometry = new THREE.PlaneGeometry(30, 30);
    const floorMaterial = new THREE.MeshStandardMaterial({
        color: 0x111827,
        roughness: 0.8,
        metalness: 0.2
    });
    const floor = new THREE.Mesh(floorGeometry, floorMaterial);
    floor.rotation.x = -Math.PI / 2;
    floor.position.y = -0.01;
    floor.receiveShadow = true;
    scene3D.scene.add(floor);
}

function createGrid() {
    const gridHelper = new THREE.GridHelper(30, 30, 0x1e2d45, 0x1e2d45);
    gridHelper.material.opacity = 0.3;
    gridHelper.material.transparent = true;
    scene3D.scene.add(gridHelper);
}

function getDeviceColor(status) {
    switch (status) {
        case 'Running': return 0x00e676;
        case 'Idle': return 0xffd740;
        case 'Fault': return 0xff5252;
        case 'Offline': return 0x556680;
        case 'Maintenance': return 0x7c4dff;
        default: return 0x8899b4;
    }
}

function createLabelSprite(text, color) {
    const canvas = document.createElement('canvas');
    canvas.width = 256;
    canvas.height = 64;
    const ctx = canvas.getContext('2d');

    const r = 16;
    const w = canvas.width, h = canvas.height;
    ctx.beginPath();
    ctx.moveTo(r, 0);
    ctx.lineTo(w - r, 0);
    ctx.quadraticCurveTo(w, 0, w, r);
    ctx.lineTo(w, h - r);
    ctx.quadraticCurveTo(w, h, w - r, h);
    ctx.lineTo(r, h);
    ctx.quadraticCurveTo(0, h, 0, h - r);
    ctx.lineTo(0, r);
    ctx.quadraticCurveTo(0, 0, r, 0);
    ctx.closePath();

    const hex = '#' + new THREE.Color(color).getHexString();
    ctx.fillStyle = hex;
    ctx.fill();

    ctx.fillStyle = '#ffffff';
    ctx.font = 'bold 22px "Microsoft YaHei", sans-serif';
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText(text, w / 2, h / 2);

    const texture = new THREE.CanvasTexture(canvas);
    texture.minFilter = THREE.LinearFilter;
    const material = new THREE.SpriteMaterial({
        map: texture,
        transparent: true,
        depthTest: false,
        depthWrite: false
    });
    const sprite = new THREE.Sprite(material);
    sprite.scale.set(2.5, 0.625, 1);
    return sprite;
}

function createDeviceModel(device, col, row, totalRows) {
    const group = new THREE.Group();
    const color = getDeviceColor(device.status);

    const spacingX = 5;
    const spacingZ = 4;
    const x = col === 0 ? -spacingX / 2 : spacingX / 2;
    const z = row * spacingZ - (totalRows - 1) * spacingZ / 2;
    group.position.set(x, 0, z);

    group.rotation.y = col === 0 ? -Math.PI / 2 : Math.PI / 2;

    const cachedModel = scene3D.modelCache[device.type] || scene3D.modelCache['default'];
    if (cachedModel) {
        const modelClone = cachedModel.clone(true);
        modelClone.traverse(child => {
            if (child.isMesh && child.material) {
                if (Array.isArray(child.material)) {
                    child.material = child.material.map(m => m.clone());
                } else {
                    child.material = child.material.clone();
                }
                child.castShadow = true;
                child.receiveShadow = true;
            }
        });

        const box = new THREE.Box3().setFromObject(modelClone);
        const size = new THREE.Vector3();
        box.getSize(size);
        const maxDim = Math.max(size.x, size.y, size.z);
        if (maxDim > 0) {
            const targetSize = 3;
            const scale = targetSize / maxDim;
            modelClone.scale.setScalar(scale);
        }

        const scaledBox = new THREE.Box3().setFromObject(modelClone);
        modelClone.position.x -= scaledBox.getCenter(new THREE.Vector3()).x;
        modelClone.position.z -= scaledBox.getCenter(new THREE.Vector3()).z;
        modelClone.position.y -= scaledBox.min.y;

        group.add(modelClone);
    } else {
        const fallbackGeom = new THREE.BoxGeometry(1.5, 2, 1.5);
        const fallbackMat = new THREE.MeshStandardMaterial({
            color: color,
            emissive: color,
            emissiveIntensity: 0.15,
            roughness: 0.4,
            metalness: 0.3
        });
        const fallbackMesh = new THREE.Mesh(fallbackGeom, fallbackMat);
        fallbackMesh.position.y = 1;
        fallbackMesh.castShadow = true;
        fallbackMesh.receiveShadow = true;
        group.add(fallbackMesh);

        const topEdge = new THREE.EdgesGeometry(fallbackGeom);
        const edgeMat = new THREE.LineBasicMaterial({ color: 0x00e5ff, linewidth: 1 });
        const edges = new THREE.LineSegments(topEdge, edgeMat);
        edges.position.copy(fallbackMesh.position);
        group.add(edges);
    }

    const baseGeometry = new THREE.CylinderGeometry(1.2, 1.4, 0.1, 24);
    const baseMaterial = new THREE.MeshStandardMaterial({
        color: 0x1a2332,
        roughness: 0.6,
        metalness: 0.4
    });
    const base = new THREE.Mesh(baseGeometry, baseMaterial);
    base.position.y = -0.05;
    base.receiveShadow = true;
    group.add(base);

    const labelSprite = createLabelSprite(device.name, color);
    labelSprite.position.y = 3.8;
    labelSprite.userData = { baseColor: color };
    group.add(labelSprite);

    group.userData = { deviceId: device.id, isDevice: true, labelSprite: labelSprite, baseColor: color };

    return group;
}

function update3DDevices() {
    if (!scene3D.initialized) return;

    scene3D.deviceMeshes.forEach(mesh => {
        scene3D.scene.remove(mesh);
    });
    scene3D.deviceMeshes = [];

    const typeFilter = document.getElementById('deviceTypeFilter')?.value || '';
    const statusFilter = document.getElementById('deviceStatusFilter')?.value || '';

    let filteredDevices = state.devices.filter(d => {
        if (d.type === '废气处理设备') return false;
        if (typeFilter && d.type !== typeFilter) return false;
        if (statusFilter && d.status !== statusFilter) return false;
        return true;
    });

    const thDevices = filteredDevices.filter(d => d.type === '温湿度传感器');
    const meshDevices = filteredDevices.filter(d => d.type !== '温湿度传感器');

    updateTHPanel(thDevices);

    meshDevices.sort((a, b) => {
        const na = parseInt(a.name.match(/\d+/)?.[0] || '0');
        const nb = parseInt(b.name.match(/\d+/)?.[0] || '0');
        return na - nb;
    });

    const totalCols = 2;
    const totalRows = Math.ceil(meshDevices.length / totalCols);

    meshDevices.forEach((device, index) => {
        const col = 1 - (index % 2);
        const row = Math.floor(index / 2);
        const mesh = createDeviceModel(device, col, row, totalRows);
        scene3D.scene.add(mesh);
        scene3D.deviceMeshes.push(mesh);
    });

    const countEl = document.getElementById('deviceCount3d');
    if (countEl) {
        countEl.textContent = `设备: ${meshDevices.length}`;
    }
}

function updateTHPanel(thDevices) {
    const panel = document.getElementById('sceneTHPanel');
    if (!panel) return;

    if (thDevices.length === 0) {
        panel.style.display = 'none';
        return;
    }

    panel.style.display = 'block';
    const device = thDevices[0];
    const params = device.parameters || [];
    const tempParam = params.find(p => p.name && p.name.includes('温度'));
    const humiParam = params.find(p => p.name && p.name.includes('湿度'));

    const tempEl = document.getElementById('thTemperature');
    const humiEl = document.getElementById('thHumidity');
    const statusEl = document.getElementById('thStatus');

    if (tempEl) {
        if (tempParam && tempParam.currentValue != null) {
            tempEl.textContent = `${tempParam.currentValue.toFixed(1)} °C`;
        } else {
            tempEl.textContent = '-- °C';
        }
    }
    if (humiEl) {
        if (humiParam && humiParam.currentValue != null) {
            humiEl.textContent = `${humiParam.currentValue.toFixed(1)} %RH`;
        } else {
            humiEl.textContent = '-- %RH';
        }
    }
    if (statusEl) {
        const isOnline = device.status === 'Running';
        statusEl.textContent = isOnline ? '在线' : '离线';
        statusEl.className = 'th-panel-status' + (isOnline ? '' : ' offline');
    }
}

function onDeviceClick(event) {
    const canvas = event.target;
    const rect = canvas.getBoundingClientRect();
    scene3D.mouse.x = ((event.clientX - rect.left) / rect.width) * 2 - 1;
    scene3D.mouse.y = -((event.clientY - rect.top) / rect.height) * 2 + 1;

    scene3D.raycaster.setFromCamera(scene3D.mouse, scene3D.camera);

    const allMeshes = [];
    scene3D.deviceMeshes.forEach(group => {
        group.traverse(child => {
            if (child.isMesh) {
                allMeshes.push(child);
            }
        });
    });

    const intersects = scene3D.raycaster.intersectObjects(allMeshes, false);

    if (intersects.length > 0) {
        let target = intersects[0].object;
        while (target && !target.userData.isDevice) {
            target = target.parent;
        }

        if (target && target.userData.isDevice) {
            selectDevice(target.userData.deviceId);
        }
    } else {
        deselectDevice();
    }
}

function onDeviceHover(event) {
    const canvas = event.target;
    const rect = canvas.getBoundingClientRect();
    scene3D.mouse.x = ((event.clientX - rect.left) / rect.width) * 2 - 1;
    scene3D.mouse.y = -((event.clientY - rect.top) / rect.height) * 2 + 1;

    scene3D.raycaster.setFromCamera(scene3D.mouse, scene3D.camera);

    const allMeshes = [];
    scene3D.deviceMeshes.forEach(group => {
        group.traverse(child => {
            if (child.isMesh) {
                allMeshes.push(child);
            }
        });
    });

    const intersects = scene3D.raycaster.intersectObjects(allMeshes, false);

    canvas.style.cursor = intersects.length > 0 ? 'pointer' : 'default';
}

function selectDevice(deviceId) {
    const device = state.devices.find(d => d.id === deviceId);
    if (!device) return;

    scene3D.selectedDevice = deviceId;

    scene3D.deviceMeshes.forEach(mesh => {
        if (mesh.userData.deviceId === deviceId) {
            if (mesh.userData.labelSprite) {
                mesh.userData.labelSprite.scale.set(3.5, 0.875, 1);
                mesh.userData.labelSprite.material.opacity = 1;
            }
        } else {
            if (mesh.userData.labelSprite) {
                mesh.userData.labelSprite.scale.set(2.5, 0.625, 1);
                mesh.userData.labelSprite.material.opacity = 0.85;
            }
        }
    });

    showDeviceDetail(device);
}

function deselectDevice() {
    scene3D.selectedDevice = null;

    scene3D.deviceMeshes.forEach(mesh => {
        if (mesh.userData.labelSprite) {
            mesh.userData.labelSprite.scale.set(2.5, 0.625, 1);
            mesh.userData.labelSprite.material.opacity = 0.85;
        }
    });

    const placeholder = document.querySelector('.detail-placeholder');
    const content = document.getElementById('deviceDetailContent');
    if (placeholder) placeholder.style.display = 'flex';
    if (content) content.style.display = 'none';
}

function showDeviceDetail(device) {
    const placeholder = document.querySelector('.detail-placeholder');
    const content = document.getElementById('deviceDetailContent');
    if (placeholder) placeholder.style.display = 'none';
    if (content) content.style.display = 'block';

    const statusEl = document.getElementById('detailStatus');
    statusEl.className = `detail-status ${device.status.toLowerCase()}`;

    document.getElementById('deviceName3d').textContent = device.name;
    document.getElementById('deviceCode3d').textContent = device.code;
    document.getElementById('deviceType3d').textContent = device.type;
    document.getElementById('deviceLocation3d').textContent = device.location;

    const protocolMap = {
        'ModbusTcp': 'Modbus TCP',
        'SiemensS7': 'Siemens S7',
        'MitsubishiMc': 'Mitsubishi MC',
        'ModbusRtu': 'Modbus RTU (串口)'
    };
    document.getElementById('deviceProtocol3d').textContent = protocolMap[device.protocol] || device.protocol;

    const serialRow = document.getElementById('serialInfoRow');
    if (device.protocol === 'ModbusRtu') {
        serialRow.style.display = 'flex';
        document.getElementById('deviceSerial3d').textContent =
            `${device.serialPort}, ${device.baudRate}, ${device.dataBits}${device.stopBits === 'One' ? 'N' : device.stopBits === 'Two' ? '2' : '1.5'}${device.parity === 'None' ? 'N' : device.parity === 'Odd' ? 'O' : 'E'}`;
    } else {
        serialRow.style.display = 'none';
    }

    document.getElementById('deviceUpdated3d').textContent =
        new Date(device.lastUpdated).toLocaleString('zh-CN');

    const paramsList = document.getElementById('deviceParamsList');
    if (device.parameters && device.parameters.length > 0) {
        const paramOrder = ['班产计数', '总产计数', '更换电极计数', '定位销计数', '焊点计数', '温度', '湿度'];
        const sortedParams = [...device.parameters].sort((a, b) => {
            const extractKey = name => {
                for (const key of paramOrder) {
                    if (name.includes(key)) return key;
                }
                return name;
            };
            const keyA = extractKey(a.name);
            const keyB = extractKey(b.name);
            const idxA = paramOrder.indexOf(keyA);
            const idxB = paramOrder.indexOf(keyB);
            if (idxA === -1 && idxB === -1) return a.name.localeCompare(b.name);
            if (idxA === -1) return 1;
            if (idxB === -1) return -1;
            return idxA - idxB;
        });
        paramsList.innerHTML = sortedParams.map(p => {
            const isAlarm = p.enableAlarm && (p.currentValue < p.minThreshold || p.currentValue > p.maxThreshold);
            return `
                <div class="param-item${isAlarm ? ' alarm' : ''}">
                    <div class="param-item-info">
                        <div class="param-item-name">${esc(p.name)}</div>
                        <div class="param-item-value${isAlarm ? ' alarm' : ''}">
                            ${p.currentValue != null ? p.currentValue.toFixed(1) : '--'}
                            <span class="param-item-unit">${esc(p.unit)}</span>
                        </div>
                    </div>
                    <div class="param-item-status">
                        <div class="status-dot${isAlarm ? ' alarm' : ''}"></div>
                    </div>
                </div>`;
        }).join('');
    } else {
        paramsList.innerHTML = '<p style="color:var(--text-muted);font-size:0.8rem;">暂无参数数据</p>';
    }
}

function animate3D() {
    scene3D.animationId = requestAnimationFrame(animate3D);

    const time = Date.now() * 0.001;

    scene3D.deviceMeshes.forEach((mesh, index) => {
        if (mesh.userData.labelSprite) {
            const isSelected = mesh.userData.deviceId === scene3D.selectedDevice;
            const baseOpacity = isSelected ? 1 : 0.85;
            mesh.userData.labelSprite.material.opacity = baseOpacity + Math.sin(time * 2 + index) * 0.1;
        }
    });

    scene3D.controls.update();
    scene3D.renderer.render(scene3D.scene, scene3D.camera);
}

function onResize3D() {
    if (!scene3D.initialized) return;

    const container = document.getElementById('scene3d')?.parentElement;
    if (!container) return;

    const width = container.clientWidth;
    const height = container.clientHeight;

    scene3D.camera.aspect = width / height;
    scene3D.camera.updateProjectionMatrix();
    scene3D.renderer.setSize(width, height);
}

function resetCamera() {
    if (!scene3D.initialized) return;

    scene3D.camera.position.set(12, 8, 12);
    scene3D.camera.lookAt(0, 0, 0);
    scene3D.controls.reset();
}

document.getElementById('deviceTypeFilter')?.addEventListener('change', () => {
    update3DDevices();
});

document.getElementById('deviceStatusFilter')?.addEventListener('change', () => {
    update3DDevices();
});

document.getElementById('resetCameraBtn')?.addEventListener('click', () => {
    resetCamera();
});

const originalNavigateTo = navigateTo;
navigateTo = function(page) {
    originalNavigateTo(page);

    if (page === 'devices') {
        setTimeout(() => {
            if (!scene3D.initialized) {
                init3DScene();
            } else {
                update3DDevices();
                if (!scene3D.modelsLoaded && scene3D.preloadPromise) {
                    scene3D.preloadPromise.then(() => {
                        update3DDevices();
                    });
                }
            }
            onResize3D();
        }, 50);
    }
};