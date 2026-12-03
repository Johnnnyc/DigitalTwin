# ESP32 阿里云 Tablestore 数据采集项目

## 项目说明

本项目使用MicroPython在ESP32上实现传感器数据采集，并将数据写入阿里云Tablestore数据库。

### 对应上位机项目参数

本项目模拟**数控机床CNC-A1**的设备参数，与上位机项目保持一致：

| 参数名称 | 单位 | 最小阈值 | 最大阈值 | 告警 |
|---------|------|---------|---------|------|
| 温度 | °C | 0 | 80 | ✓ |
| 转速 | RPM | 800 | 2000 | ✓ |
| 振动 | mm/s | 0 | 2.0 | ✓ |
| 电流 | A | 5 | 40 | ✓ |

### 表结构设计

```
主键：
  - DeviceCode (字符串): 设备编码
  - ParameterName (字符串): 参数名称
  - Timestamp (整数): 时间戳（毫秒）

属性列：
  - Value (浮点数): 参数值
  - IsAlarm (布尔值): 是否告警
```

## 文件说明

| 文件 | 说明 |
|-----|------|
| `config.py` | 配置文件（WiFi、Tablestore、设备参数） |
| `tablestore_client.py` | 阿里云Tablestore客户端 |
| `sensor.py` | 传感器数据读取模块 |
| `main.py` | 主程序入口 |

## 使用方法

### 1. 安装MicroPython固件

1. 下载ESP32 MicroPython固件：https://micropython.org/download/esp32/
2. 使用esptool烧录固件：
   ```bash
   esptool.py --chip esp32 --port COMx erase_flash
   esptool.py --chip esp32 --port COMx write_flash -z 0x1000 esp32-xxxx.bin
   ```

### 2. 配置参数

编辑 `config.py` 文件：

```python
# WiFi配置
WIFI_SSID = "your_wifi_ssid"
WIFI_PASSWORD = "your_wifi_password"

# 阿里云Tablestore配置（请填写你自己的实例信息）
TABLESTORE_ENDPOINT = "https://YOUR_INSTANCE.cn-hangzhou.ots.aliyuncs.com"
TABLESTORE_INSTANCE_NAME = "YOUR_INSTANCE_NAME"
TABLESTORE_ACCESS_KEY_ID = "YOUR_ACCESS_KEY_ID"
TABLESTORE_ACCESS_KEY_SECRET = "YOUR_ACCESS_KEY_SECRET"
TABLESTORE_TABLE_NAME = "DeviceParameterData"
```

### 3. 上传文件到ESP32

使用ampy或rshell上传文件：

```bash
# 使用ampy
ampy --port COMx put config.py
ampy --port COMx put tablestore_client.py
ampy --port COMx put sensor.py
ampy --port COMx put main.py

# 使用rshell
rshell --port COMx
cp config.py /pyboard/
cp tablestore_client.py /pyboard/
cp sensor.py /pyboard/
cp main.py /pyboard/
```

### 4. 运行程序

通过串口终端连接ESP32，程序会自动运行：

```
==================================================
ESP32 阿里云Tablestore数据采集系统
设备: ESP32数控机床传感器 (ESP32-CNC-A1)
位置: 一号车间
==================================================

=== 连接WiFi ===
SSID: your_wifi_ssid
正在连接...
WiFi连接成功
IP地址: 192.168.1.100

=== 开始数据采集 ===
采集间隔: 5秒
上传间隔: 30秒

--- 采集传感器数据 ---
  温度: 67.32
  转速: 1523.45
  振动: 0.756
  电流: 26.12

=== 上传数据到Tablestore ===
待上传数据: 24条
  批量写入成功，共24条数据
上传成功
```

## 硬件要求

- ESP32开发板
- MicroPython固件
- WiFi网络连接
- （可选）真实传感器模块

## 扩展说明

### 使用真实传感器

修改 `sensor.py` 文件，将模拟数据替换为真实传感器读取：

```python
from machine import ADC, Pin
import math

class SensorReader:
    def __init__(self):
        # 初始化ADC引脚
        self.temp_adc = ADC(Pin(34))
        self.temp_adc.atten(ADC.ATTN_11DB)
    
    def read_temperature(self):
        # 读取ADC值并转换为温度
        adc_value = self.temp_adc.read()
        voltage = adc_value * 3.3 / 4095
        # 根据传感器特性转换为温度
        temperature = (voltage - 0.5) * 100
        return round(temperature, 2)
```

### 数据上传策略

- **采集间隔** (`COLLECTION_INTERVAL`): 每5秒采集一次传感器数据
- **上传间隔** (`UPLOAD_INTERVAL`): 每30秒批量上传一次（累积6条数据）
- 批量上传可减少网络请求次数，提高效率

## 注意事项

1. 确保ESP32有稳定的WiFi连接
2. 阿里云AccessKey请妥善保管，不要泄露
3. 实际使用时建议将敏感配置移到单独的配置文件中
4. 添加看门狗定时器防止程序卡死