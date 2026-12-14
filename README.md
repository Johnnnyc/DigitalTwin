# DigitalTwin 数字孪生生产现场监控系统

> 面向汽车车架/桥壳焊装产线的上位机监控平台：串口总线采集凸焊单元产量、Modbus TCP 采集四台废气处理（除尘）设备、OPC UA 采集各线体传感器屏蔽状态，统一汇总到 Web 大屏、3D 设备视图与废气处理监控页，并按周期归档到 SQL Server、按计划推送钉钉群。

---

## 1. 项目定位

| 维度 | 说明 |
| --- | --- |
| 现场对象 | 凸焊线 12 个焊接单元、桥壳 A/B/C 线、横梁线、排气段、4 台除尘设备、环境温湿度传感器 |
| 核心价值 | 把多协议、多通道的现场数据统一成一套「设备 + 参数 + 状态」模型，前端只对接 SignalR 与少量 REST 接口 |
| 运行形态 | ASP.NET Core 自托管（WinExe），默认监听 `http://0.0.0.0:5155`，可发布到 IIS |
| 数据落地 | 本地 SQLite（实时/趋势/报警历史）+ SQL Server「车架线」库（除尘归档）+ 阿里云 Tablestore（可选云端） |
| 消息触达 | 钉钉机器人 Markdown 推送（传感器屏蔽状态、OPC UA 断连告警） |

---

## 2. 总体架构

```mermaid
flowchart TB
    subgraph FIELD["现场设备层"]
        W1["凸焊单元 1~10 / 18 / 20<br/>Modbus RTU 从站"]
        TH["温湿度传感器<br/>Modbus RTU 从站 0x01"]
        EX["除尘 PLC<br/>主动推送 74 字节帧"]
        OPC["各线体 OPC UA 服务器<br/>横梁 / 桥壳 / 排气 ..."]
        ESP["ESP32 传感器节点<br/>MQTT → 数据集成"]
    end

    subgraph ACQ["采集层（后台服务）"]
        SP["SerialPortService<br/>COM3 总线"]
        ET["ExhaustTcpService<br/>独立 TCP 通道"]
        PLC["PlcCommunicationService<br/>通用 PLC 轮询"]
        OU["OpcUaService<br/>节点读写 + 缓存"]
        TS["TablestoreService<br/>批量写入"]
    end

    subgraph CORE["业务编排层"]
        DC["DataCollectionService<br/>2 秒主采集循环"]
        AR["ExhaustArchiveService<br/>每 5 分钟归档"]
        EG["ExhaustEnergyService<br/>电能统计"]
        SM["SensorMaskNotificationService<br/>定时通知"]
        AN["AnalysisService<br/>看板/趋势/报警"]
        DT["DingTalkService<br/>钉钉推送"]
    end

    subgraph STORE["存储层"]
        SQ[("SQLite<br/>digitaltwin.db")]
        SS[("SQL Server<br/>车架线.除尘数据")]
        OTS[("Tablestore<br/>DeviceParameterData")]
    end

    subgraph UI["展示层"]
        HUB["SignalR Hub<br/>/hub/digitaltwin"]
        API["REST API<br/>/api/*"]
        WEB["Web 前端<br/>index.html + js/css"]
    end

    W1 --> SP
    TH --> SP
    EX --> ET
    OPC --> OU
    ESP --> OTS

    SP --> DC
    ET --> DC
    PLC --> DC
    DC --> SQ
    DC --> HUB
    DC --> TS --> OTS

    ET --> AR --> SS
    SS --> EG --> API
    OU --> SM --> DT
    SQ --> AN --> API

    HUB --> WEB
    API --> WEB
```

**分层职责**

| 层 | 关键文件 | 职责 |
| --- | --- | --- |
| 采集层 | `Services/SerialPortService.cs`、`ExhaustTcpService.cs`、`PlcCommunicationService.cs`、`OpcUaService.cs` | 只负责「把字节流变成结构体」，不做业务判断 |
| 编排层 | `Services/DataCollectionService.cs` 等 | 定时调度、缓存、状态判定、告警、写库、推送 |
| 展示层 | `wwwroot/index.html`、`js/dashboard.js`、`js/exhaust.js` | 纯消费 SignalR 推送与 REST 查询，不持有业务规则 |

---

## 3. 目录结构

```
DigitalTwin.sln
├─ DigitalTwin.Api/                 # 主上位机（ASP.NET Core 9.0）
│  ├─ Program.cs                    # 依赖注入、建库播种、构建时间戳注入、静态文件
│  ├─ Controllers/                  # REST 接口
│  │  ├─ DevicesController.cs       # 设备 CRUD
│  │  ├─ AnalysisController.cs      # 看板 / 趋势 / 报警
│  │  ├─ SensorMaskController.cs    # 横梁、桥壳传感器屏蔽
│  │  └─ ExhaustEnergyController.cs # 除尘电能柱状图
│  ├─ Hubs/DigitalTwinHub.cs        # SignalR 中心
│  ├─ Services/                     # 采集 + 业务服务
│  ├─ Models/                       # 设备/参数/配置模型
│  ├─ Data/AppDbContext.cs          # SQLite 上下文
│  ├─ wwwroot/                      # 前端（5 个页面 + 4 个 CSS + 2 个业务 JS）
│  ├─ appsettings.example.json      # 配置模板（真实 appsettings.json 不入库）
│  ├─ web.config                    # IIS 发布配置
│  └─ 废气处理设备点位排布.xlsx      # 18 DW 点位权威文档
├─ DigitalTwin.WinForms/            # 3D 场景设计器（Form1 + DesignCanvas + ToolboxPanel）
├─ ESP32-Tablestore/                # MicroPython 采集端（ESP32 → EMQX → Tablestore）
├─ serial/                          # Python 串口库（供离线调试脚本使用）
└─ download-js.py                   # 前端三方库（three.js / chart.js / signalr）下载脚本
```

---

## 4. 技术栈

| 领域 | 选型 |
| --- | --- |
| 后端 | .NET 9.0 / ASP.NET Core（`OutputType=WinExe`，自宿主） |
| 实时推送 | SignalR（`/hub/digitaltwin`） |
| ORM | EF Core 9 + SQLite（`EnsureCreated` 建库，非迁移模式） |
| 工业通信 | HslCommunication 7.0（Modbus TCP / S7 / MC）、System.IO.Ports（RTU）、OpcUaHelper 2.2.1 |
| 数据库驱动 | System.Data.OleDb（SQLOLEDB 写 SQL Server，规避加密协商问题） |
| 云端 | Aliyun.TableStore.SDK 6.0 |
| 前端 | 原生 HTML/CSS/JS + three.js r128 + Chart.js 4 + SignalR 8（全部本地化，无 CDN 依赖） |

---

## 5. 数据采集链路（过程图）

### 5.1 主采集循环

`DataCollectionService` 是唯一的主时钟，默认 2 秒一轮。所有采集结果先进入内存缓存，再统一写库、统一推送，避免前端各自轮询。

```mermaid
sequenceDiagram
    autonumber
    participant DC as DataCollectionService
    participant SP as SerialPortService(COM3)
    participant ET as ExhaustTcpService
    participant PLC as PlcCommunicationService
    participant DB as SQLite
    participant HUB as SignalR
    participant TS as Tablestore

    loop 每 2 秒
        DC->>DC: CreateScope + 载入 Devices(含 Parameters)
        alt COM3 可用
            DC->>SP: SendTemperatureHumidityCommand(slaveId)
            SP-->>DC: 300ms 后读缓存（温度/湿度）
            DC->>DC: 取凸焊单元缓存（20 字节帧）
        end
        DC->>ET: ReadOnceAsync()（确保接收循环在跑）
        ET-->>DC: 各站点最新帧（1~4 桶）
        DC->>PLC: 非 RTU 设备逐点读寄存器
        DC->>DC: 参数赋值 + 阈值比对 + 状态机
        DC->>DB: SaveChanges（参数值 / 状态历史）
        DC->>TS: 异步批量写（Enabled 时）
        DC->>HUB: DeviceDataUpdate（全量设备快照）
        DC->>HUB: ExhaustDataUpdate（逐站点原始 72 字节）
    end
```

### 5.2 COM3 串口总线（凸焊单元 + 温湿度）

一条 RS485 总线上混跑两类帧，靠首字节区分，解析失败按「滑动 1 字节重同步」处理。

```mermaid
flowchart LR
    A["COM3 字节流"] --> B{"首字节"}
    B -->|"0x00 且第2字节 1~10/18/20"| C["凸焊帧 20 字节"]
    B -->|"0x01 + 0x03 + 0x04"| D["温湿度帧 9 字节"]
    B -->|"0x02"| E["废气帧（历史 RTU 路径）"]
    C --> C1["班产 / 总产 / 更换电极<br/>定位销 / 焊点计数"]
    D --> D1["CRC16 校验 → 温度 / 湿度"]
    C --> F{"帧完整?"}
    D --> F
    F -->|"否"| G["等待更多字节"]
    F -->|"是"| H["解析 → 触发事件 → 缓存"]
    H --> I["丢弃已处理字节，继续"]
```

### 5.3 废气处理独立 Modbus TCP 通道

现场除尘 PLC 是**主动推送**模式：建连后不发请求，设备按周期自行下发 74 字节帧。因此该通道不做轮询，只被动接收。

```mermaid
sequenceDiagram
    autonumber
    participant ET as ExhaustTcpService
    participant PLC as 除尘PLC
    participant P as ExhaustFrameParser
    participant DC as DataCollectionService
    participant AR as ArchiveService

    ET->>PLC: TcpClient.Connect(ExhaustTcp配置的Ip与Port)
    PLC-->>ET: 持续推送 74 字节帧
    loop 每收到数据
        ET->>ET: 累积到缓冲区（容量 = 74 × 16）
        ET->>ET: 读偏移 72 的站点编号
        alt 站点编号 ∈ {1,2,3,4}
            ET->>P: Parse(raw, slaveId)
            P-->>ET: ExhaustData（含 RawData 72 字节）
            ET->>ET: 按站点写入 _lastDataByStation
            ET-->>DC: ExhaustDataReceived 事件
        else 站点编号非法（数据流错位）
            ET->>ET: 丢弃 1 字节，滑动重同步
        end
    end
    Note over ET,PLC: 断线 → 关闭连接 → 等待 RetryIntervalSeconds(15s) 后重连
    ET-->>AR: GetLastData(station) 供 5 分钟归档
```

### 5.4 废气帧结构（18 DW / 74 字节）

```
字节偏移  0    4    8    12   16   20   24   28   32 ... 52   56   60   64   68   72   74
          |    |    |    |    |    |    |    |    |      |    |    |    |    |    |    |
        [Bool区 3字节] [Real1] [Real2] ...                        [Real14] [站点编号]
          DW0  DW1  DW2 ...                                        DW17    第37寄存器
```

- 1 DW = 4 字节，大端字节序（高字节在前），与西门子 PLC 内存一致
- Bool 连续排布在字节 0~2（0.0 ~ 2.0），按字节内位号从低位起算
- Real 为 IEEE754 大端，从偏移 4 起每 4 字节一个，最后一个位于偏移 68
- 第 37 个寄存器（偏移 72）为站点编号，是**数据路由的唯一依据**

**点位映射表（16 个 Real 点位）**

| DW | 字节偏移 | 参数名 | 单位 | 页面位置 |
| --- | --- | --- | --- | --- |
| DW1 | 4 | 压差量程上限 | Pa | 核心参数 / 聚合压力 |
| DW2 | 8 | 废气温度 | ℃ | 核心参数（含报警比对） |
| DW3 | 12 | 温度高报警设定 | ℃ | 核心参数 |
| DW4 | 16 | 风机设定频率 | Hz | 核心参数 / 负载率分母 |
| DW5 | 20 | 风机运行频率 | Hz | 核心参数 / 频率偏差 |
| DW6 | 24 | 风机运行电流 | A | 核心参数 + 运行判据（>50A） |
| DW7 | 28 | 风机频率远程设定 | Hz | 核心参数 |
| DW8~10 | 32 / 36 / 40 | A/B/C 相电压 | V | 三相电参量 |
| DW11~13 | 44 / 48 / 52 | A/B/C 相电流 | A | 三相电参量 |
| DW14 | 56 | 累计电能 | kWh | 电能图表数据源（归档） |
| DW15 | 60 | 进口压力 | Pa | 设备全息图 |
| DW16 | 64 | 出口压力 | Pa | 设备全息图 |
| DW17 | 68 | 箱体温度 | ℃ | 设备全息图 |

**Bool 位定义（字节 0~2）**

| 位地址 | 含义 | 位地址 | 含义 |
| --- | --- | --- | --- |
| 0.0 | 远程模式（false=就地） | 1.2 | 远程·水泵运行 |
| 0.1 | 自动模式（false=手动） | 1.3 | 远程·水泵停止 |
| 0.2 | 就地·风机运行 | 1.4 | 远程·排风扇运行 |
| 0.3 | 就地·风机停止 | 1.5 | 远程·排风扇停止 |
| 0.4 | 就地·水泵运行 | 1.6 | 压差报警启用 |
| 0.5 | 就地·水泵停止 | 1.7 | 温度报警启用 |
| 0.6 | 就地·排风扇运行 | 2.0 | 液位报警 |
| 0.7 | 就地·排风扇停止 | 1.0 | 远程·风机运行 |
| 1.1 | 远程·风机停止 | — | — |

> 完整点位文档见 `废气处理设备点位排布.xlsx`（概览 / 点位排布 / 聚合状态 / 空洞与保留 / DW 映像 五个工作表）。

### 5.5 运行状态软判据

现场存在「运行位未置位但设备实际在运行」的情况，因此前端、归档、设备状态三处统一采用**或逻辑**：

```mermaid
flowchart LR
    A["就地风机运行位<br/>0.2"] --> OR
    B["远程风机运行位<br/>1.0"] --> OR
    C["水泵运行位<br/>0.4 / 1.2"] --> OR
    D["排风扇运行位<br/>0.6 / 1.4"] --> OR
    E["风机电流 > 50A"] --> OR
    OR{"任一成立?"} -->|"是"| R["运行中"]
    OR -->|"否"| S["已停止"]
```

### 5.6 归档与电能统计

```mermaid
flowchart TB
    A["ExhaustTcpService 各站点最新帧"] --> B{"最近 2 分钟内<br/>收到过数据?"}
    B -->|"否"| C["跳过，不写入陈旧数据"]
    B -->|"是"| D["按 23 列构造 INSERT"]
    D --> E[("SQL Server<br/>车架线.除尘数据")]
    E --> F["ExhaustEnergyService"]
    F --> G["窗口起点前补 1 条基准样本"]
    G --> H["相邻样本做差 → 按时段累加"]
    H --> I{"差值为负?"}
    I -->|"是"| J["按 0 处理（电表清零/回绕）"]
    I -->|"否"| K["计入桶"]
    K --> L["GET /api/exhaustenergy<br/>labels + values + total"]
```

- 统计窗口：`hour` = 过去 24 个整点（选今天）或该自然日 24 小时；`day` = 整月逐日；`month` = 整年逐月
- 归档表由服务自动建表（先 `SELECT OBJECT_ID` 检查，再 `CREATE TABLE`），字段含站点名称、时间、运行状态/模式、频率电流、温度压力、三相电参量、累计电能、三个报警位

### 5.7 传感器屏蔽通知

```mermaid
sequenceDiagram
    autonumber
    participant T as 定时器(默认 08:00/20:00)
    participant SM as SensorMaskNotificationService
    participant CFG as OpcUaConfigService
    participant OU as OpcUaService
    participant DT as DingTalkService

    T->>SM: 触发检查
    SM->>CFG: 读 config.xlsx（序号/站点/Endpoint/NodeId/类型）
    SM->>OU: ReadHengliangStationsAsync(按 Endpoint 分组 + 并发限流)
    OU-->>SM: 各站点 {Masked, Online, 屏蔽开始时间, 持续时长}
    alt 有屏蔽站点
        SM->>DT: 屏蔽清单 Markdown
    else 全部离线
        SM->>DT: OPC UA 断连告警
    else 全部正常且 SendAllClear=true
        SM->>DT: 一切正常
    end
    alt 发送失败
        SM->>SM: 冷却 RetryCooldownMinutes(10) 后自动重试
    end
```

---

## 6. 前端页面与导航

```mermaid
flowchart LR
    subgraph SHELL["单页外壳"]
        SB["侧边栏导航"]
        TB["顶栏：连接徽标 / 实时时钟 / 全屏 / 主题"]
    end
    SB --> P1["监控大屏 dashboard"]
    SB --> P2["设备管理 devices（3D 场景）"]
    SB --> P3["设备状态 trends"]
    SB --> P4["报警记录 alarms（占位）"]
    SB --> P5["废气处理 exhaust"]

    P1 --> P1A["5 张统计卡：总数/运行/待机/故障/离线"]
    P1 --> P1B["设备实时卡片网格 + 搜索"]
    P1 --> P1C["参数趋势图 Chart.js"]
    P1 --> P1D["报警记录列表"]

    P2 --> P2A["three.js 3D 场景（除尘设备已排除）"]
    P2 --> P2B["类型/状态筛选 + 重置视角"]
    P2 --> P2C["温湿度浮层"]
    P2 --> P2D["点击设备 → 详情面板"]

    P3 --> P3A["子页签：设备运行数据"]
    P3 --> P3B["子页签：传感器屏蔽<br/>桥壳/前后幅/排气/横梁/摆臂"]

    P5 --> P5A["站点切换条 1~4"]
    P5 --> P5B["区域1 运行总览"]
    P5 --> P5C["设备外观全息 SVG"]
    P5 --> P5D["核心参数（18 DW 分组）"]
    P5 --> P5E["远程控制控制台 + 电能柱状图"]
    P5 --> P5F["底部 18 DW 寄存器映射表"]
```

**废气处理页布局**

```
┌──────────────────────────────────────────────────────────────┐
│ 除尘设备  [桥壳A/B] [桥壳C] [横梁] [排气]   通讯状态提示       │
├───────────────┬───────────────────┬──────────────────────────┤
│ 区域1 运行总览 │ 核心参数           │ 远程控制控制台            │
│ 运行模式       │  组1 风机运行      │  远程模式/风机/水泵/排风扇 │
│ 系统状态       │  组2 废气与报警    │  一键启动 / 一键停止       │
│ 通讯状态       │  组3 三相电参量    │  ────────────────────    │
│ 故障计数       │  组4 压力与温度    │  电能消耗分析 小时/日/月   │
│ 累计帧数       │                    │  柱状图 + 合计 kWh        │
├───────────────┴───────────────────┴──────────────────────────┤
│ 设备外观全息图（风机/箱体/管路/温度标注）                       │
├──────────────────────────────────────────────────────────────┤
│ 18 DW 寄存器映射表  DW0 … DW17（10 + 8 两行）                  │
└──────────────────────────────────────────────────────────────┘
```

**前端实时数据流**

```mermaid
flowchart LR
    HUB["SignalR"] -->|"ExhaustDataUpdate<br/>StationId + RawBytes[72]"| JS["exhaust.js<br/>stationBufs[1..4]"]
    JS -->|"只重绘当前 activeStation"| UI["页面控件"]
    JS -->|"其余站点静默更新缓存"| BAR["站点切换条状态"]
    JS -->|"切换按钮只改 activeStation"| JS
    TICK["setInterval 心跳"] -->|"> 5 秒无数据"| TO["标记通讯中断"]
```

> 关键设计：四个站点各自维护 72 字节缓冲与 DataView，切换按钮**只切换当前显示哪一桶**，不重连、不重订阅，切换瞬间即可渲染历史帧。

---

## 7. REST 接口清单

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| GET | `/api/devices` | 全量设备（含参数，按参数语义排序：班产→总产→电极→定位销→焊点→温度→湿度） |
| GET | `/api/devices/{id}` | 单设备详情 |
| POST | `/api/devices` | 新增设备 |
| PUT | `/api/devices/{id}/status` | 更新设备状态 |
| DELETE | `/api/devices/{id}` | 删除设备（级联删除参数与数据点） |
| GET | `/api/analysis/dashboard` | 看板汇总（各状态计数 + 设备快照 + `IsAlarm`） |
| GET | `/api/analysis/trend/{deviceId}?parameter=温度&hours=24` | 参数趋势 |
| GET | `/api/analysis/alarms?hours=24` | 报警历史 |
| GET | `/api/sensormask/hengliang` | 横梁线各站点屏蔽状态 |
| GET | `/api/sensormask/qiaoke` | 桥壳线各站点屏蔽状态（附线体 A/B/C） |
| GET | `/api/exhaustenergy?station=1&mode=hour&date=2026-12-14` | 除尘电能柱状图数据 |

**SignalR 事件**

| 事件 | 载荷 | 消费方 |
| --- | --- | --- |
| `Connected` | `connectionId` | 顶栏连接徽标 |
| `DeviceDataUpdate` | 设备数组（Id/Name/Code/Type/Location/Status/Parameters） | `dashboard.js` 大屏、3D 页 |
| `ExhaustDataUpdate` | 单站点帧（StationId + RawBytes + 全部业务字段） | `exhaust.js` |

---

## 8. 数据模型

### 8.1 SQLite（本地实时库）

```mermaid
erDiagram
    Device ||--o{ DeviceParameter : "1:N 级联删除"
    DeviceParameter ||--o{ ParameterDataPoint : "1:N 级联删除"
    Device ||--o{ DeviceStatusHistory : "1:N 级联删除"

    Device {
        Guid Id PK
        string Code "唯一索引"
        string Name
        string Type "焊接工位/温湿度传感器/废气处理设备"
        int Status "Offline/Running/Idle/Fault/Maintenance"
        int Protocol "ModbusTcp/S7/MC/ModbusRtu"
        string IpAddress
        int Port
        byte SlaveId "除尘设备=站点编号"
        string SerialPort
        int BaudRate
    }
    DeviceParameter {
        Guid Id PK
        Guid DeviceId FK
        string Name
        string Unit
        double CurrentValue
        double MinThreshold
        double MaxThreshold
        bool EnableAlarm
        string RegisterAddress "字节偏移.位号"
        int DataType
    }
```

### 8.2 SQL Server 归档表（`车架线.dbo.除尘数据`）

`Id` 自增主键 + 站点名称 + 时间 + 运行状态/模式 + 16 个工艺量 + 3 个报警位，共 23 个业务列。表不存在时由服务自动创建。

### 8.3 种子数据

| 类型 | 数量 | 说明 |
| --- | --- | --- |
| 焊接工位 | 12 | `TH-1`~`TH-10`、`TH-18`、`TH-20`，COM3 / 9600-8-N-1，每个含班产/总产/电极/定位销/焊点 5 参数 |
| 温湿度传感器 | 1 | `THS-F1`，COM3，温度 -10~50℃、湿度 20~80%RH |
| 废气处理设备 | 4 | `EXH-1`~`EXH-4`，Modbus TCP，`SlaveId` = 站点编号，16 个参数 |

启动时会清理历史遗留设备（旧编码/旧车间位置），保证设备清单与新点位表一致。

---

## 9. 构建与部署

### 9.1 静态资源防缓存（构建时间戳注入）

历史上靠手工改 `?v=20260723d` 这类版本号，经常忘记改导致浏览器复用旧 JS。现改为全自动：

```mermaid
flowchart LR
    A["dotnet build"] --> B["MSBuild 目标 GenerateBuildVersion<br/>BeforeTargets=CoreCompile"]
    B --> C["生成 obj/BuildVersion.g.cs<br/>internal const string Stamp = yyyyMMddHHmmss"]
    C --> D["编译进程序集"]
    D --> E["Program.cs 中间件拦截 GET /index.html"]
    E --> F["正则替换全部 ?v=... → ?v=Stamp"]
    F --> G["响应头 no-cache, no-store, must-revalidate"]
    G --> H["浏览器必然重新拉取 js/css"]
```

要点：
- `WriteLinesToFile` 的 `Lines` 属性以 `;` 作分隔符，代码中的分号必须转义为 `%3B`，否则生成的文件会出现 CS1002 语法错误
- 中间件只处理 `/index.html`，静态资源本身仍走 `UseStaticFiles`，不额外开销
- `index.html` 里所有 `?v=` 都会被替换，新增 js/css 无需特意维护版本号

### 9.2 启动流程

```mermaid
flowchart TB
    A["Program.cs 启动"] --> B["UseUrls(0.0.0.0:5155)"]
    B --> C["BackgroundServiceExceptionBehavior=Ignore<br/>单服务异常不拖垮主机"]
    C --> D["注册 DI：单例采集服务 / 后台服务 / 配置节"]
    D --> E["EnsureCreated + SeedDataService.InitializeAsync"]
    E --> F["OpcUaConfigService.LoadConfigAsync(config.xlsx)"]
    F --> G["OpcUaService.ConnectAsync"]
    G --> H["UseDefaultFiles + 时间戳注入中间件"]
    H --> I["UseStaticFiles（补 .glb/.gltf/.obj/.fbx MIME）"]
    I --> J["UseCors + MapControllers + MapHub"]
    J --> K["启动 DataCollection / Archive / SensorMask 三个后台服务"]
```

### 9.3 发布

| 场景 | 方式 |
| --- | --- |
| 本地调试 | `dotnet run --project DigitalTwin.Api`，访问 `http://localhost:5155` |
| IIS | 使用 `Properties/PublishProfiles/FolderProfile.pubxml` 发布，`web.config` 已配置 `AspNetCoreModuleV2` + `inprocess` |
| 计划任务/服务 | 数据库路径已固定为 `AppContext.BaseDirectory/digitaltwin.db`，避免工作目录为 `System32` 时库文件建错位置 |

---

## 10. 配置说明

配置模板见 `DigitalTwin.Api/appsettings.example.json`，复制为 `appsettings.json` 后按现场填写（真实配置已被 `.gitignore` 排除）。

| 配置节 | 关键项 | 说明 |
| --- | --- | --- |
| `ExhaustTcp` | `Ip` / `Port` / `Stations` / `RegisterCount=37` / `RetryIntervalSeconds` | 除尘独立 TCP 通道 |
| `ExhaustArchive` | `Enabled` / `DataSource` / `InitialCatalog` / `TableName` / `IntervalMinutes=5` / `OnlineTimeoutMinutes=2` / `RunCurrentThreshold=50` | 归档到 SQL Server |
| `OpcUa` | `OperationTimeoutMs` / `CacheTtlMs` / `MaxConcurrentEndpointReads` | 节点读超时、缓存、并发上限 |
| `SensorMaskNotification` | `Mode`(Interval/Scheduled/IntervalAndScheduled) / `Schedules` / `RetryCooldownMinutes` / `SendAllClear` | 屏蔽通知策略 |
| `DingTalk` | `Webhooks[]`（Url + Secret）/ `RetryCount` | 多群推送，Secret 为空则不签名 |
| `Tablestore` | `Enabled` / `Endpoint` / `AccessKeyId` / `AccessKeySecret` / `TableName` | 默认 `Enabled=false`，仅写本地 |

---

## 11. 子项目

| 子项目 | 技术 | 用途 |
| --- | --- | --- |
| `DigitalTwin.WinForms` | .NET 9 WinForms | 3D 场景设计器：`DesignCanvas` 拖拽画布 + `ToolboxPanel` 控件工具箱，用于生成/调试场景布局 |
| `ESP32-Tablestore` | MicroPython | ESP32 采集温度/转速/振动/电流 → MQTT(EMQX Cloud) → 数据集成 → Tablestore；`config.example.py` 提供模板，`config.py` 不入库 |
| `serial` | Python | 串口库（pyserial 精简版），供离线调试脚本读取 COM3 原始帧 |
| `download-js.py` | Python | 下载 three.js / Chart.js / SignalR / GLTFLoader 到 `wwwroot/js`，保证现场无外网也能运行 |

---

## 12. 设计约定与注意事项

1. **单一解析器原则**：`ExhaustFrameParser` 是废气字节布局的唯一权威，TCP 与历史 RTU 两条通道共用，避免两套偏移。
2. **站点编号即路由键**：`SlaveId` 与站点编号 1~4 严格对应，缓存、归档、SignalR 分桶、前端切换全部以它为键。
3. **通道隔离**：废气 74 字节大帧绝不走 COM3，避免挤占串口带宽影响凸焊与温湿度的采集节奏。
4. **新鲜度门槛**：SignalR 只推 10 秒内的帧，归档只写 2 分钟内收到过数据的站点，前端 5 秒无数据即显示通讯中断 —— 三处阈值共同防止「断线后仍显示正常」。
5. **字节数组序列化陷阱**：SignalR 会把 `byte[]` 序列化成 base64 字符串，因此下发前显式转成 `int[]`，前端才能按下标索引。
6. **状态口径统一**：页面、归档、设备状态三处必须用同一套运行判据（运行位 OR 电流阈值），否则会出现「页面运行中、库里已停止」。
7. **3D 场景排除除尘设备**：除尘设备只存在于废气处理页，`dashboard.js` 在构建网格时直接过滤 `type === '废气处理设备'`，避免模型与实际外观不符。
8. **敏感文件不入库**：`appsettings.json`、`config.xlsx`、`*.db`、`ESP32-Tablestore/config.py`、`wwwroot/models/*.glb` 均在 `.gitignore` 中。

---

## 13. 快速开始

```bash
git clone https://github.com/Johnnnyc/DigitalTwin.git
cd DigitalTwin

# 1. 准备配置
copy DigitalTwin.Api\appsettings.example.json DigitalTwin.Api\appsettings.json
#    填写 ExhaustTcp / ExhaustArchive / DingTalk 等现场参数

# 2. 准备 OPC UA 配置（传感器屏蔽功能需要）
#    把 config.xlsx 放到 DigitalTwin.Api\ 下
#    字段：序号 / 站点名称 / 服务器地址 / 用户名 / 密码 / 节点ID / 类型 / 使能

# 3. 运行
dotnet run --project DigitalTwin.Api
# 浏览器打开 http://localhost:5155
```

前端三方库若缺失，执行 `python download-js.py` 补齐。