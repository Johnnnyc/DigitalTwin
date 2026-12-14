/* ============================================
   废气处理设备远程监控中心 — 页面逻辑
   独立作用域运行，避免与主看板脚本冲突

   四台除尘设备共用一条独立 Modbus TCP 通道，
   设备回传的第 37 个寄存器即站点编号（1~4），
   后端按站点编号把帧分桶推送，本页为每个站点
   各保留一份 72 字节缓冲，切换按钮只切换当前
   显示哪一桶，自动刷新逻辑保持不变。
   ============================================ */
(function () {
/* ---------------------------------------------------------------------
   数据层：西门子式 32 位 DW（1 DW = 4 字节），18 DW = 72 字节（36 个保持寄存器）
   点位表里的偏移是【字节偏移 . 位号】：
     Bool  0.0 → 第 0 字节第 0 位，连续排布在 0.0~2.0
     Real  4.0 → 第 4 字节起 4 字节 IEEE754 大端，最后一个 Real 位于 68.0
   --------------------------------------------------------------------- */
const DW_COUNT = 18;                 // 显示 18 个 DW
const NB = 72;                       // 实际缓冲 18 DW = 72 字节

/* ---- 运行判据：现场存在运行位（0.2/1.0）未置位、但设备实际已在运行的情况，
        此时运行电流已达上百安，因此电流超过该阈值同样判定为运行中 ---- */
const RUN_AMP_THRESHOLD = 50;        // 运行电流阈值（A）

/* ---- 站点定义：编号 → 名称，与后端 SeedDataService 中的映射一致 ---- */
const STATION_NAMES = { 1:'桥壳A/B除尘', 2:'桥壳C除尘', 3:'横梁除尘', 4:'排气除尘' };
const STATION_ORDER = [1, 2, 3, 4];

/* ---- 每站点一份缓冲，避免切换后另一台设备的数据串台 ---- */
/* 除 72 字节原始缓冲外，每站点还维护一组统计量：
     frames     累计接收帧数
     lastFrameTs 上一帧到达时间（用于计算风机运行时长）
     runSec     风机运行累计秒数                */
const stationBufs = {};
function getStation(id){
  if (!stationBufs[id]){
    const buf = new Uint8Array(NB);
    stationBufs[id] = {
      buf, view: new DataView(buf.buffer), ok: false, at: 0,
      frames: 0, lastFrameTs: 0, runSec: 0
    };
  }
  return stationBufs[id];
}
STATION_ORDER.forEach(getStation);

/* 当前显示所用的缓冲与视图：切换站点时整体指向该站点的缓冲，读函数无需改动 */
let activeStation = 1;
let BUF = getStation(activeStation).buf;
let VIEW = getStation(activeStation).view;

function inRange(off, len){
  return off >= 0 && (off + len) <= NB;
}
/* ---- Bool ---- */
function getBit(byteOff, bitNo){
  if (!inRange(byteOff, 1)) return false;
  return ((BUF[byteOff] >> bitNo) & 1) === 1;
}
function setBit(byteOff, bitNo, v){
  if (!inRange(byteOff, 1)) return;
  if (v) BUF[byteOff] |= (1 << bitNo);
  else    BUF[byteOff] &= ~(1 << bitNo);
}
/* ---- Real（4 字节，大端）---- */
function getReal(byteOff){
  if (!inRange(byteOff, 4)) return 0;
  const f = VIEW.getFloat32(byteOff, false);
  return Number.isFinite(f) ? f : 0;
}
function setReal(byteOff, val){
  if (!inRange(byteOff, 4)) return;
  VIEW.setFloat32(byteOff, val, false);
}
/* ---- UDInt（4 字节）---- */
function getUDInt(byteOff){
  if (!inRange(byteOff, 4)) return 0;
  return VIEW.getUint32(byteOff, false);
}
function setUDInt(byteOff, val){
  if (!inRange(byteOff, 4)) return;
  VIEW.setUint32(byteOff, val >>> 0, false);
}
/* ---- Int（2 字节有符号）---- */
function getInt(byteOff){
  if (!inRange(byteOff, 2)) return 0;
  return VIEW.getInt16(byteOff, false);
}
function setInt(byteOff, val){
  if (!inRange(byteOff, 2)) return;
  VIEW.setInt16(byteOff, val, false);
}
/* ---- 取某个 DW 的 32 位十进制值（底部映射表用）---- */
function getDWord(i){
  const off = i * 4;
  if (off + 4 > NB) return 0;
  return VIEW.getUint32(off, false);
}

/* ===================== 渲染 ===================== */
const $ = id => document.getElementById(id);

function fmt1(v){ return (Math.round(v*10)/10).toFixed(1); }
function fmt2(v){ return (Math.round(v*100)/100).toFixed(2); }

function stateOf(runBit, stopBit){
  if (getBit(runBit[0], runBit[1])) return 'run';
  if (getBit(stopBit[0], stopBit[1])) return 'stop';
  return 'idle';
}

function setDeviceState(el, state){
  if (!el) return;
  el.classList.remove('run','stop','stopstate');
  if (state === 'run') el.classList.add('run');
  else { el.classList.add('stop'); el.classList.add('stopstate'); }
}

function render(){
  /* ---- 区域1 ---- */
  const remote = getBit(0, 0);
  const auto = getBit(0, 1);
  const modeText = (remote ? '远程' : '就地') + (auto ? '自动' : '手动');
  $('v-runmode').textContent = modeText;

  const fanRun   = getBit(0,2) || getBit(1,0);
  const fanStop  = getBit(0,3) || getBit(1,1);
  const pumpRun  = getBit(0,4) || getBit(1,2);
  const pumpStop = getBit(0,5) || getBit(1,3);
  const roomRun  = getBit(0,6) || getBit(1,4);
  const roomStop = getBit(0,7) || getBit(1,5);

  // 运行电流超过阈值时视为运行中（运行位可能未置位，现场以电流为准）
  const ampRunning = getReal(24) > RUN_AMP_THRESHOLD;

  const anyRun = fanRun || pumpRun || roomRun || ampRunning;
  const sysEl = $('v-sysstate');
  sysEl.textContent = anyRun ? '运行中' : '已停止';
  sysEl.className = 'val' + (anyRun ? '' : ' warn');

  const st = getStation(activeStation);
  const fresh = st.ok && (Date.now() - st.at) < COMM_TIMEOUT;
  $('v-comm').textContent = fresh ? '正常' : '中断';
  $('v-comm').className = 'val' + (fresh ? '' : ' err');

  const dpEn  = getBit(1,6);
  const tpEn  = getBit(1,7);
  const lvAl  = getBit(2,0);
  let faults = 0;
  if (fanStop && !fanRun) faults++;
  if (tpEn && getReal(8) > getReal(12)) faults++;
  if (lvAl) faults++;
  $('v-fault').textContent = faults;
  $('v-fault').className = 'val' + (faults ? ' err' : '');

  /* ---- 核心参数：全部 18 个 DW 点位 ---- */
  const freq    = getReal(20),  setF   = getReal(16), remSet = getReal(28),
        amp     = getReal(24),  temp   = getReal(8),  tempAl = getReal(12),
        press   = getReal(4),   energy = getReal(56),
        vA      = getReal(32),  vB     = getReal(36), vC     = getReal(40),
        iA      = getReal(44),  iB     = getReal(48), iC     = getReal(52),
        inP     = getReal(60),  outP   = getReal(64), boxT   = getReal(68);

  /* 组1 风机运行 */
  $('p-freq').innerHTML      = fmt1(freq) + '<u>Hz</u>';
  $('p-set').innerHTML       = fmt1(setF) + '<u>Hz</u>';
  $('p-remoteset').innerHTML = fmt1(remSet) + '<u>Hz</u>';
  $('p-amp').innerHTML       = fmt1(amp) + '<u>A</u>';

  const dev = freq - setF;
  $('p-dev').innerHTML = fmt1(dev) + '<u>Hz</u>';
  $('p-dev').className = 'v' + (Math.abs(dev) > 2 ? ' err' : '');

  const loadPct = setF > 0 ? Math.min(100, Math.max(0, (freq / setF) * 100)) : 0;
  $('p-load').innerHTML = Math.round(loadPct) + '<u>%</u>';
  $('p-load').className = 'v' + (loadPct < 60 ? ' amber' : ' g');

  /* 组2 废气与报警 */
  $('p-temp').innerHTML = Math.round(temp) + '<u>℃</u>';
  $('p-tempalarm').innerHTML = Math.round(tempAl) + '<u>℃</u>';

  const margin = tempAl - temp;
  $('p-tempmargin').innerHTML = Math.round(margin) + '<u>℃</u>';
  $('p-tempmargin').className = 'v' + (margin <= 5 ? ' err' : margin <= 15 ? ' amber' : ' g');

  $('p-pressure').innerHTML = Math.round(press) + '<u>Pa</u>';
  $('p-dpalarm').textContent = dpEn ? '启用' : '未启用';
  $('p-dpalarm').className = 'v' + (dpEn ? ' amber' : '');
  $('p-tpalarm').textContent = tpEn ? '启用' : '未启用';
  $('p-tpalarm').className = 'v' + (tpEn ? ' amber' : '');

  /* 设备全息图实时测点：把进出口压力、压差值、箱体温度标到对应管路/箱体位置
     压差值 = 出口压力 - 进口压力，即滤筒前后的阻力损失 */
  const dpVal = outP - inP;
  $('f-inpress').textContent  = fmt1(inP) + ' Pa';
  $('f-outpress').textContent = fmt1(outP) + ' Pa';
  $('f-dp').textContent       = fmt1(dpVal) + ' Pa';
  $('f-boxtemp').textContent  = fmt1(boxT) + ' ℃';

  // 压差超过量程上限（量程有效时）视为滤筒堵塞；箱体温度超过 80℃ 视为超温
  const dpBad = press > 0 && dpVal > press;
  $('f-dp').setAttribute('fill', dpBad ? '#ff8fb8' : '#a9ffe0');
  $('f-boxtemp').setAttribute('fill', boxT > 80 ? '#ff8fb8' : '#ffcb74');

  /* 组3 电能计量：电能由设备直接上传（DW14），此处只做显示 */
  const stData = getStation(activeStation);

  $('p-energy').innerHTML = fmt2(energy) + '<u>kWh</u>';
  $('p-runtime').innerHTML = Math.round(stData.runSec / 60) + '<u>min</u>';

  /* 视在功率 S = 3 × 平均相电压 × 平均相电流（三相平衡近似），由三相电参直接算出 */
  const vAvg = (vA + vB + vC) / 3;
  const iAvg = (iA + iB + iC) / 3;
  const apparent = (3 * vAvg * iAvg) / 1000;   // kVA
  $('p-apparent').innerHTML = fmt1(apparent) + '<u>kVA</u>';

  /* 组4 三相电压 / 电流 */
  $('p-va').innerHTML = fmt1(vA) + '<u>V</u>';
  $('p-vb').innerHTML = fmt1(vB) + '<u>V</u>';
  $('p-vc').innerHTML = fmt1(vC) + '<u>V</u>';
  $('p-ia').innerHTML = fmt1(iA) + '<u>A</u>';
  $('p-ib').innerHTML = fmt1(iB) + '<u>A</u>';
  $('p-ic').innerHTML = fmt1(iC) + '<u>A</u>';
  $('p-vavg').innerHTML = fmt1(vAvg) + '<u>V</u>';
  $('p-iavg').innerHTML = fmt1(iAvg) + '<u>A</u>';

  /* 三相电压偏低/偏高着色：设备上传的是相电压（额定 220V），按 ±10% 判据 */
  const vClass = v => 'v' + (v > 0 && (v < 198 || v > 242) ? ' err' : '');

  $('p-va').className = vClass(vA);
  $('p-vb').className = vClass(vB);
  $('p-vc').className = vClass(vC);

  /* 运行总览补充：累计帧数、更新时间 */
  $('v-frames').textContent = stData.frames;
  $('v-updated').textContent = stData.at
    ? new Date(stData.at).toLocaleTimeString('zh-CN', { hour12: false })
    : '--:--:--';

  /* ---- 报警胶囊：三项统一口径，位为 0 时一律显示“未启用” ---- */
  const alDp = $('al-dp'), alTp = $('al-tp'), alLv = $('al-lv');
  const setAlarm = (el, on, onText, onCls) => {
    el.className = 'alarm ' + (on ? onCls : 'off');
    el.querySelector('.s').textContent = on ? onText : '未启用';
  };
  setAlarm(alDp, dpEn, '启用', 'pink');
  setAlarm(alTp, tpEn, '启用', 'amber');
  setAlarm(alLv, lvAl, '报警', 'pink');

  /* ---- 设备状态联动 ---- */
  setDeviceState($('devA'), roomRun ? 'run' : (roomStop ? 'stop' : 'idle'));
  setDeviceState($('devB'), fanRun ? 'run' : (fanStop ? 'stop' : 'idle'));
  setDeviceState($('devC'), pumpRun ? 'run' : (pumpStop ? 'stop' : 'idle'));
  setDeviceState($('devD'), roomRun ? 'run' : (roomStop ? 'stop' : 'idle'));

  /* ---- 控制按钮态 ---- */
  document.querySelectorAll('.hbtn').forEach(b => b.classList.remove('on'));
  if (remote) document.querySelector('[data-act="mode"]').classList.add('on');
  if (fanRun) document.querySelector('[data-act="fanStart"]').classList.add('on');
  if (fanStop) document.querySelector('[data-act="fanStop"]').classList.add('on');
  if (pumpRun) document.querySelector('[data-act="pumpStart"]').classList.add('on');
  if (pumpStop) document.querySelector('[data-act="pumpStop"]').classList.add('on');
  if (roomRun) document.querySelector('[data-act="fanRoomStart"]').classList.add('on');
  if (roomStop) document.querySelector('[data-act="fanRoomStop"]').classList.add('on');

  /* ---- DW 表 ---- */
  renderDWTable();

  /* ---- 切换条状态 ---- */
  renderStationBar();
}

/* ===================== 除尘设备切换条 ===================== */
const stBtns = () => document.querySelectorAll('.st-btn');

function setActiveStation(id){
  if (!STATION_NAMES[id] || id === activeStation) return;
  activeStation = id;
  const st = getStation(id);
  BUF = st.buf;
  VIEW = st.view;
  dwFirstPaint = true;          // 切换后重绘一次，避免上一台的“变化高亮”残留
  render();
  dwFirstPaint = false;
  refreshEnergyForStation();    // 电能图表跟随站点切换
}

function renderStationBar(){
  stBtns().forEach(btn => {
    const id = Number(btn.dataset.station);
    const st = getStation(id);
    const fresh = st.ok && (Date.now() - st.at) < COMM_TIMEOUT;
    btn.classList.toggle('on', id === activeStation);
    btn.classList.toggle('offline', !fresh);
  });

  const tip = $('st-tip');
  if (tip){
    const st = getStation(activeStation);
    const fresh = st.ok && (Date.now() - st.at) < COMM_TIMEOUT;
    tip.textContent = STATION_NAMES[activeStation] + ' · ' + (fresh ? '通讯正常' : '通讯中断');
    tip.className = 'ex-station-tip ' + (fresh ? 'ok' : 'err');
  }
}

stBtns().forEach(btn => {
  btn.addEventListener('click', () => setActiveStation(Number(btn.dataset.station)));
});

/* DW 表：18 格为 DW0~DW17，按 10 + 8 两行铺满（列数由 CSS 控制，窄屏自动折行） */
const dwCells = [];
function buildDWTable(){
  const t = $('dwTable');
  const rowCounts = [10, 8];
  for (let r = 0; r < rowCounts.length; r++){
    const row = document.createElement('div');
    row.className = 'dw-row' + (rowCounts[r] === 8 ? ' dw-row-8' : '');
    const n = rowCounts[r];
    for (let c = 0; c < n; c++){
      const idx = r * 10 + c;
      const cell = document.createElement('div');
      cell.className = 'dw-cell';
      cell.innerHTML = `<span class="n">DW${idx}</span><span class="x">0</span>`;
      cell.dataset.last = '0';
      dwCells[idx] = cell;
      row.appendChild(cell);
    }
    t.appendChild(row);
  }
}
let dwFirstPaint = true;
function renderDWTable(){
  for (let i = 0; i < DW_COUNT; i++){
    const cell = dwCells[i];
    if (!cell) continue;
    const x = cell.querySelector('.x');
    const full = getDWord(i);
    const val = String(full & 0xffff);   // 显示低 16 位（HMI 常用查看方式）
    cell.title = `DW${i}  32位值:${full}  HEX:0x${full.toString(16).toUpperCase().padStart(8,'0')}`;
    x.textContent = val;
    if (cell.dataset.last !== val){
      cell.dataset.last = val;
      if (!dwFirstPaint){
        cell.classList.add('chg');
        clearTimeout(cell._t);
        cell._t = setTimeout(() => cell.classList.remove('chg'), 900);
      }
    }
  }
}

/* ===================== 通讯层（独立 TCP 通道真实数据） ===================== */
/* 每站点独立记录收数时间，超过 5 秒未收到该站点的数据即视为该设备通讯中断 */
const COMM_TIMEOUT = 5000;

/* 控制下发接口：把操作写入设备的请求暂存，实际由后端 PLC/串口写寄存器实现 */
function writeToDevice(payload){
  // payload = { type:'bit'|'real', off, bit, value, station }
  return new Promise(resolve => {
    setTimeout(() => {
      if (payload.type === 'bit')  setBit(payload.off, payload.bit, payload.value);
      if (payload.type === 'real') setReal(payload.off, payload.value);
      resolve(true);
    }, 120);
  });
}

/* 接收后端推送的废气帧：按 StationId 写入对应站点的缓冲 */
function applyExhaustFrame(d){
  if (!d) return;

  const stationId = Number(d.stationId ?? d.StationId ?? 0);
  if (!STATION_NAMES[stationId]) return;

  const st = getStation(stationId);
  const raw = d.rawBytes || d.RawBytes;

  // 1) 优先使用后端解析好的原始 72 字节映像，逐字节还原现场
  if (raw && raw.length){
    const len = Math.min(raw.length, NB);
    for (let i = 0; i < len; i++) st.buf[i] = raw[i];
  } else {
    // 2) 若未提供原始映像，则用后端解析出的业务字段回填关键点位
    const b = st.buf, v = st.view;
    const setB = (off, bit, val) => { if (val) b[off] |= (1 << bit); else b[off] &= ~(1 << bit); };
    const setR = (off, val) => v.setFloat32(off, Number.isFinite(val) ? val : 0, false);

    setB(0, 0, d.isRemoteMode || d.IsRemoteMode ? 1 : 0);
    setB(0, 1, d.isAutoMode || d.IsAutoMode ? 1 : 0);
    setR(4,  d.pressureRangeMax ?? d.PressureRangeMax ?? 0);           // 压差量程上限
    setR(8,  d.exhaustTemperature ?? d.ExhaustTemperature ?? 0);       // 废气温度
    setR(12, d.temperatureHighAlarm ?? d.TemperatureHighAlarm ?? 0);   // 温度高报警设定
    setR(16, d.fanSetFrequency ?? d.FanSetFrequency ?? 0);             // 风机设定频率
    setR(20, d.fanFrequency ?? d.FanFrequency ?? 0);                   // 风机运行频率
    setR(24, d.fanCurrent ?? d.FanCurrent ?? 0);                       // 风机运行电流
    setR(28, d.fanRemoteSetFrequency ?? d.FanRemoteSetFrequency ?? 0); // 风机频率远程设定
    setR(32, d.voltageA ?? d.VoltageA ?? 0);                           // A相电压
    setR(36, d.voltageB ?? d.VoltageB ?? 0);                           // B相电压
    setR(40, d.voltageC ?? d.VoltageC ?? 0);                           // C相电压
    setR(44, d.currentA ?? d.CurrentA ?? 0);                           // A相电流
    setR(48, d.currentB ?? d.CurrentB ?? 0);                           // B相电流
    setR(52, d.currentC ?? d.CurrentC ?? 0);                           // C相电流
    setR(56, d.energyKwh ?? d.EnergyKwh ?? 0);                         // 累计电能
    setR(60, d.inletPressure ?? d.InletPressure ?? 0);                 // 进口压力
    setR(64, d.outletPressure ?? d.OutletPressure ?? 0);               // 出口压力
    setR(68, d.boxTemperature ?? d.BoxTemperature ?? 0);               // 箱体温度
  }

  /* 运行统计：电能由设备直接上传，无需本地积分；
     这里仅按相邻两帧时间差累计风机运行时长
     运行判据与状态显示保持一致：运行位置位 或 运行电流超过阈值 */
  const nowTs = Date.now();

  if (st.lastFrameTs > 0){
    const dtSec = (nowTs - st.lastFrameTs) / 1000;
    // 异常间隔（过大或为负）不计入，避免休眠/断线后一次性跳变
    if (dtSec > 0 && dtSec <= 60){
      const runBit = ((st.buf[0] >> 2) & 1) === 1 || ((st.buf[1] >> 0) & 1) === 1;
      const ampOn = st.view.getFloat32(24, false) > RUN_AMP_THRESHOLD;
      if (runBit || ampOn) st.runSec += dtSec;
    }
  }
  st.lastFrameTs = nowTs;
  st.frames += 1;

  st.ok = true;
  st.at = nowTs;

  // 只有当前显示的站点刷新时才重绘，其余站点静默更新缓存
  if (stationId === activeStation) render();
  else renderStationBar();
}

/* 通讯心跳检测：当前显示站点长时间无数据则标记中断 */
function checkComm(){
  let needRender = false;
  STATION_ORDER.forEach(id => {
    const st = getStation(id);
    if (st.ok && Date.now() - st.at > COMM_TIMEOUT){
      st.ok = false;
      if (id === activeStation) needRender = true;
    }
  });
  if (needRender) render();
  else renderStationBar();
}

/* ===================== SignalR 连接 ===================== */
let exhaustConn = null;

function bindExhaustEvents(conn){
  // 后端 DataCollectionService 每轮采集后按站点推送废气原始帧
  conn.on('ExhaustDataUpdate', applyExhaustFrame);

  conn.onreconnecting(() => {
    STATION_ORDER.forEach(id => { getStation(id).ok = false; });
    render();
  });
  conn.onclose(() => {
    STATION_ORDER.forEach(id => { getStation(id).ok = false; });
    render();
  });
}

function startExhaustSignalR(){
  if (typeof signalR === 'undefined') return;

  // 优先复用主看板 dashboard.js 已建立的连接，避免重复建立长连接
  // 说明：dashboard.js 先于本脚本加载，其顶层 const connection 在全局词法作用域可见
  try {
    if (typeof connection !== 'undefined' && connection) {
      bindExhaustEvents(connection);
      // 若主连接尚未启动，由 dashboard.js 的 startConnection 负责重连
      if (connection.state === 'Connected') {
        console.log('[废气处理] 复用主看板 SignalR 连接');
      }
      return;
    }
  } catch (e) {
    // 主连接不可用时忽略，走下面的独立连接逻辑
  }

  // 兜底：主连接不存在时自行建立一条独立连接
  exhaustConn = new signalR.HubConnectionBuilder()
    .withUrl('/hub/digitaltwin')
    .withAutomaticReconnect()
    .build();

  bindExhaustEvents(exhaustConn);

  exhaustConn.start().catch(err => {
    console.error('[废气处理] SignalR 连接失败:', err);
    setTimeout(startExhaustSignalR, 5000);
  });
}

/* ===================== 控制交互 ===================== */
const ACTIONS = {
  mode:        {label:'切换远程/就地模式', bits:[[0,0]]},
  fanStart:    {label:'远程风机启动',     bits:[[1,0,1],[1,1,0]]},
  fanStop:     {label:'远程风机停止',     bits:[[1,0,0],[1,1,1]]},
  pumpStart:   {label:'远程水泵启动',     bits:[[1,2,1],[1,3,0]]},
  pumpStop:    {label:'远程水泵停止',     bits:[[1,2,0],[1,3,1]]},
  fanRoomStart:{label:'远程排风扇启动',   bits:[[1,4,1],[1,5,0]]},
  fanRoomStop: {label:'远程排风扇停止',   bits:[[1,4,0],[1,5,1]]},
  silence:     {label:'故障消音',         bits:[]},   // 新点位表未定义消音点，仅保留按钮占位
  oneStart:    {label:'远程一键启动',     bits:[[1,0,1],[1,2,1],[1,4,1],[1,1,0],[1,3,0],[1,5,0]]},
  oneStop:     {label:'远程一键停止',     bits:[[1,0,0],[1,2,0],[1,4,0],[1,1,1],[1,3,1],[1,5,1]]}
};

let pending = null;
function askConfirm(text, cb){
  $('mText').textContent = text;
  $('mask').classList.add('show');
  pending = cb;
}
$('mCancel').onclick = () => { $('mask').classList.remove('show'); pending = null; };
$('mOk').onclick = async () => {
  $('mask').classList.remove('show');
  const cb = pending; pending = null;
  if (cb) await cb();
  render();
};

document.querySelectorAll('.hbtn').forEach(btn => {
  btn.addEventListener('click', () => {
    const act = ACTIONS[btn.dataset.act];
    if (!act) return;

    const stationName = STATION_NAMES[activeStation];

    if (btn.dataset.act === 'mode'){
      const next = !getBit(0,0) ? 1 : 0;
      askConfirm(`确认将「${stationName}」切换为${next ? '远程' : '就地'}模式？`, async () => {
        await writeToDevice({type:'bit', off:0, bit:0, value:next, station:activeStation});
      });
      return;
    }
    askConfirm(`确认对「${stationName}」执行「${act.label}」？`, async () => {
      for (const [off, bit, val] of act.bits){
        await writeToDevice({type:'bit', off, bit, value:val, station:activeStation});
      }
    });
  });
});

/* ===================== 电能消耗分析（柱状图） ===================== */
let energyChart = null;
let energyMode = 'hour';

function energyElsReady(){
  return !!($('energyChart') && $('energyTabs') && $('energyDate'));
}

function initEnergyDate(){
  const el = $('energyDate');
  if (!el || el.dataset.ready) return;
  const t = new Date();
  el.value = `${t.getFullYear()}-${String(t.getMonth()+1).padStart(2,'0')}-${String(t.getDate()).padStart(2,'0')}`;
  el.dataset.ready = '1';
}

async function loadEnergyChart(){
  if (!energyElsReady()) return;
  const canvas = $('energyChart');
  if (!canvas.getContext) return;

  const date = $('energyDate').value || '';
  const url = `/api/exhaustenergy?station=${activeStation}&mode=${energyMode}&date=${encodeURIComponent(date)}`;

  let data;
  try {
    const res = await fetch(url);
    if (!res.ok) throw new Error('HTTP ' + res.status);
    data = await res.json();
  } catch (err) {
    console.error('[电能分析] 数据加载失败:', err);
    drawEnergyChart([], [], 0, '加载失败');
    return;
  }

  drawEnergyChart(data.labels || [], data.values || [], data.total || 0, data.title || '');
}

function drawEnergyChart(labels, values, total, title){
  const canvas = $('energyChart');
  if (!canvas) return;

  if ($('energyTotal')){
    $('energyTotal').innerHTML = (Number(total) || 0).toFixed(2) + '<em>kWh</em>';
  }
  if ($('energyTitle')) $('energyTitle').textContent = title || '消耗';

  const ctx = canvas.getContext('2d');
  if (!ctx) return;

  const barColor = 'rgba(94,226,255,.72)';
  const barHover = 'rgba(126,236,255,1)';

  if (!energyChart){
    energyChart = new Chart(ctx, {
      type: 'bar',
      data: {
        labels: labels,
        datasets: [{
          label: '电能消耗',
          data: values,
          backgroundColor: barColor,
          hoverBackgroundColor: barHover,
          borderColor: 'rgba(94,226,255,.95)',
          borderWidth: 1,
          borderRadius: 3,
          borderSkipped: false,
          maxBarThickness: 18
        }]
      },
      options: {
        responsive: true,
        maintainAspectRatio: false,
        animation: { duration: 320 },
        layout: { padding: { top: 4, right: 2, bottom: 0, left: 0 } },
        plugins: {
          legend: { display: false },
          tooltip: {
            backgroundColor: 'rgba(8,22,44,.96)',
            titleColor: '#e8f6ff',
            bodyColor: '#9fd4f0',
            borderColor: 'rgba(70,190,255,.4)',
            borderWidth: 1,
            padding: 9,
            displayColors: false,
            callbacks: {
              label: c => `${(c.parsed.y || 0).toFixed(2)} kWh`
            }
          }
        },
        scales: {
          x: {
            grid: { display: false, drawBorder: false },
            ticks: {
              color: '#7fa4c6',
              font: { size: 9.5 },
              maxRotation: 0,
              autoSkip: true,
              autoSkipPadding: 6,
              callback: function(v, i){
                const txt = this.getLabelForValue(v);
                const total = this.chart.data.labels.length;
                // 小时模式 24 柱过密，只显示偶数小时
                if (energyMode === 'hour') return (i % 2 === 0) ? txt : '';
                if (energyMode === 'day' && total > 20) return (i % 3 === 0) ? txt : '';
                return txt;
              }
            }
          },
          y: {
            beginAtZero: true,
            grid: { color: 'rgba(70,190,255,.12)', drawBorder: false },
            border: { display: false },
            ticks: {
              color: '#7fa4c6',
              font: { size: 9.5 },
              maxTicksLimit: 5,
              callback: v => v >= 1000 ? (v / 1000).toFixed(1) + 'k' : v
            }
          }
        }
      }
    });
    return;
  }

  energyChart.data.labels = labels;
  energyChart.data.datasets[0].data = values;
  energyChart.update();
}

function bindEnergyControls(){
  const tabs = $('energyTabs');
  if (tabs && !tabs.dataset.bound){
    tabs.dataset.bound = '1';
    tabs.querySelectorAll('.etab').forEach(btn => {
      btn.addEventListener('click', () => {
        tabs.querySelectorAll('.etab').forEach(b => b.classList.remove('on'));
        btn.classList.add('on');
        energyMode = btn.dataset.mode || 'hour';
        loadEnergyChart();
      });
    });
  }

  const dateEl = $('energyDate');
  if (dateEl && !dateEl.dataset.bound){
    dateEl.dataset.bound = '1';
    dateEl.addEventListener('change', loadEnergyChart);
  }
}

function refreshEnergyForStation(){
  if (!energyElsReady()) return;
  loadEnergyChart();
}

/* ===================== 启动 ===================== */
buildDWTable();
render();
dwFirstPaint = false;

// 电能消耗分析：初始化日期选择器并加载首屏数据
initEnergyDate();
bindEnergyControls();
loadEnergyChart();

// 接入真实数据：建立 SignalR 连接并启动通讯心跳检测
startExhaustSignalR();
setInterval(checkComm, 1000);
})();