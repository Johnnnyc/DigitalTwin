/* ============================================
   废气处理设备远程监控中心 — 页面逻辑
   独立作用域运行，避免与主看板脚本冲突
   ============================================ */
(function () {
/* ---------------------------------------------------------------------
   数据层：西门子式 32 位 DW（1 DW = 4 字节），25 DW = 100 字节
   点位表里的偏移是【字节偏移 . 位号】：
     Bool  0.0  → 第 0 字节第 0 位
     Real  2.0  → 第 2 字节起 4 字节 IEEE754 大端
     UDInt 44.0 → 第 44 字节起 4 字节无符号
     Int   48.0 → 第 48 字节起 2 字节有符号
   --------------------------------------------------------------------- */
const DW_COUNT = 25;                 // 显示 25 个 DW
const NB = 104;                      // 实际缓冲 26 DW，容纳末尾跨界浮点
const BUF = new Uint8Array(NB);
const VIEW = new DataView(BUF.buffer);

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

/* ===================== 初始模拟数据 ===================== */
function initData(){
  BUF.fill(0);
  // 就地位全部 0
  // 远程手动/自动 = 远程(1)
  setBit(0, 7, 1);
  // 远程启动位
  setBit(1, 0, 1);   // 远程风机启动
  setBit(1, 2, 1);   // 远程水泵启动
  setBit(1, 4, 1);   // 远程排风扇启动
  // 报警启用位
  setBit(56, 0, 0);  // 压差报警未启用
  setBit(56, 1, 1);  // 温度报警启用
  setBit(56, 2, 0);  // 液位报警正常
  setBit(56, 3, 1);  // 远程时现场一键启停启用

  // Real 量程/设定
  setReal(2, 500);    // 压差量程上限
  setReal(6, 0);      // 压差量程下限
  setReal(10, 80);    // 温度超高报警
  setReal(14, 200);   // 温度量程上限
  setReal(18, 64);    // 温度量程下限（此处作为当前温度显示源）
  setReal(22, 70);    // 温度高报警
  setReal(26, 35);    // 风机频率设定值
  setReal(30, 33.8);  // 风机运行频率
  setReal(34, 12.9);  // 风机运行电流
  setReal(40, 35);    // 风机频率远程设定
  setReal(94, 5.1);   // 有功功率显示(kW)

  // 电参量
  setReal(58, 380); setReal(62, 382); setReal(66, 378);
  setReal(70, 658); setReal(74, 655); setReal(78, 660);
  setReal(82, 12.4); setReal(86, 11.8); setReal(90, 12.1);
  setReal(98, 5.3);

  // 有功功率 UDInt 44.0
  setUDInt(44, 5100);
  // 多功能表数据 Int 48.0 / 50.0 / 52.0 / 54.0
  setInt(48, 12); setInt(50, 0); setInt(52, 0); setInt(54, 0);
}

/* ===================== 渲染 ===================== */
const $ = id => document.getElementById(id);

function fmt1(v){ return (Math.round(v*10)/10).toFixed(1); }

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
  const remote = getBit(0, 7);
  const auto = !getBit(0, 6);
  const modeText = (remote ? '远程' : '就地') + (auto ? '自动' : '手动');
  $('v-runmode').textContent = modeText;

  const fanRun   = getBit(1,0) || getBit(0,0);
  const fanStop  = getBit(1,1) || getBit(0,1);
  const pumpRun  = getBit(1,2) || getBit(0,2);
  const pumpStop = getBit(1,3) || getBit(0,3);
  const roomRun  = getBit(1,4) || getBit(0,4);
  const roomStop = getBit(1,5) || getBit(0,5);

  const anyRun = fanRun || pumpRun || roomRun;
  const sysEl = $('v-sysstate');
  sysEl.textContent = anyRun ? '运行中' : '已停止';
  sysEl.className = 'val' + (anyRun ? '' : ' warn');

  $('v-comm').textContent = commOK ? '正常' : '中断';
  $('v-comm').className = 'val' + (commOK ? '' : ' err');

  const dpEn  = getBit(56,0);
  const tpEn  = getBit(56,1);
  const lvAl  = getBit(56,2);
  let faults = 0;
  if (fanStop && !fanRun) faults++;
  if (tpEn && getReal(18) > getReal(22)) faults++;
  if (lvAl) faults++;
  $('v-fault').textContent = faults;
  $('v-fault').className = 'val' + (faults ? ' err' : '');

  /* ---- 核心参数 ---- */
  const freq = getReal(30), setF = getReal(26), amp = getReal(34),
        temp = getReal(18), pow = getReal(94);
  $('p-freq').innerHTML = fmt1(freq) + '<u>Hz</u>';
  $('p-set').innerHTML  = fmt1(setF) + '<u>Hz</u>';
  $('p-amp').innerHTML  = fmt1(amp) + '<u>A</u>';
  $('p-temp').innerHTML = Math.round(temp) + '<u>℃</u>';
  $('p-pow').innerHTML  = fmt1(pow) + '<u>kW</u>';

  /* ---- 报警胶囊 ---- */
  const alDp = $('al-dp'), alTp = $('al-tp'), alLv = $('al-lv');
  alDp.querySelector('.s').textContent = dpEn ? '启用' : '未启用';
  alTp.querySelector('.s').textContent = tpEn ? '启用' : '未启用';
  alTp.querySelector('.s').style.color = tpEn ? 'var(--amber)' : '#8fb6d6';
  alLv.querySelector('.s').textContent = lvAl ? '报警' : '正常';
  alLv.querySelector('.s').style.color = lvAl ? 'var(--rose)' : 'var(--green)';

  /* ---- 设备状态联动 ---- */
  setDeviceState($('devA'), roomRun ? 'run' : (roomStop ? 'stop' : 'idle'));
  setDeviceState($('devB'), fanRun ? 'run' : (fanStop ? 'stop' : 'idle'));
  setDeviceState($('devC'), pumpRun ? 'run' : (pumpStop ? 'stop' : 'idle'));
  setDeviceState($('devD'), roomRun ? 'run' : (roomStop ? 'stop' : 'idle'));

  /* ---- 按钮态 ---- */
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
}

/* DW 表：4 行 × 10 格，前 25 格为 DW0~DW24 */
const dwCells = [];
function buildDWTable(){
  const t = $('dwTable');
  const rowCounts = [10, 10, 5];
  for (let r = 0; r < rowCounts.length; r++){
    const row = document.createElement('div');
    row.className = 'dw-row';
    const n = rowCounts[r];
    for (let c = 0; c < n; c++){
      const idx = r * 10 + c;
      const cell = document.createElement('div');
      cell.className = 'dw-cell';
      cell.innerHTML = `<span class="n">DW${idx}</span><span class="x">0</span>`;
      cell.dataset.last = '0';
      if (r === 2) cell.style.gridColumn = 'span 2';   // 末行 5 格跨两列铺满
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

/* ===================== 通讯层（预留真实网关） ===================== */
let commOK = true;

/* 统一写入接口：真实环境替换此函数即可接 WebSocket / Modbus 网关 */
function writeToDevice(payload){
  // payload = { type:'bit'|'real', off, bit, value }
  return new Promise(resolve => {
    setTimeout(() => {
      if (payload.type === 'bit')  setBit(payload.off, payload.bit, payload.value);
      if (payload.type === 'real') setReal(payload.off, payload.value);
      resolve(true);
    }, 120);
  });
}

/* 模拟通讯：每 1.2s 刷新运行频率/电流/温度 */
function simTick(){
  if (!commOK) return;
  let f = getReal(30);
  const target = getReal(40) || 35;
  f += (target - f) * 0.05 + (Math.random() - 0.5) * 0.25;
  setReal(30, Math.max(0, Math.min(50, f)));

  let t = getReal(18);
  t += (Math.random() - 0.5) * 0.7;
  setReal(18, Math.max(45, Math.min(78, t)));

  let a = getReal(34);
  a += (Math.random() - 0.5) * 0.25;
  setReal(34, Math.max(8, Math.min(16, a)));

  render();
}

/* ===================== 控制交互 ===================== */
const ACTIONS = {
  mode:        {label:'切换远程/就地模式', bits:[[0,7]]},
  fanStart:    {label:'远程风机启动',     bits:[[1,0,1],[1,1,0]]},
  fanStop:     {label:'远程风机停止',     bits:[[1,0,0],[1,1,1]]},
  pumpStart:   {label:'远程水泵启动',     bits:[[1,2,1],[1,3,0]]},
  pumpStop:    {label:'远程水泵停止',     bits:[[1,2,0],[1,3,1]]},
  fanRoomStart:{label:'远程排风扇启动',   bits:[[1,4,1],[1,5,0]]},
  fanRoomStop: {label:'远程排风扇停止',   bits:[[1,4,0],[1,5,1]]},
  silence:     {label:'故障消音',         bits:[[38,2,1]]},
  oneStart:    {label:'远程一键启动',     bits:[[38,0,1],[1,0,1],[1,2,1],[1,4,1],[1,1,0],[1,3,0],[1,5,0]]},
  oneStop:     {label:'远程一键停止',     bits:[[38,1,1],[1,0,0],[1,2,0],[1,4,0],[1,1,1],[1,3,1],[1,5,1]]}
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

    if (btn.dataset.act === 'mode'){
      const next = !getBit(0,7) ? 1 : 0;
      askConfirm(`确认切换为${next ? '远程' : '就地'}模式？`, async () => {
        await writeToDevice({type:'bit', off:0, bit:7, value:next});
      });
      return;
    }
    askConfirm(`确认执行「${act.label}」？`, async () => {
      for (const [off, bit, val] of act.bits){
        await writeToDevice({type:'bit', off, bit, value:val});
      }
    });
  });
});

/* ===================== 启动 ===================== */
buildDWTable();
initData();
render();
dwFirstPaint = false;
setInterval(simTick, 1200);
})();