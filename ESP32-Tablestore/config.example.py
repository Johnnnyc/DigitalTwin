# ============================================================
# ESP32 数据采集项目 - 配置文件（示例）
# 使用方法：复制本文件为 config.py 并填写你自己的参数
# 架构：ESP32 -> EMQX Cloud -> 数据集成 -> Tablestore
# ============================================================

# WiFi 网络配置
WIFI_SSID = "YOUR_WIFI_SSID"
WIFI_PASSWORD = "YOUR_WIFI_PASSWORD"

# ============================================================
# EMQX Cloud MQTT 配置
# ============================================================
MQTT_BROKER = "YOUR_EMQX_CLOUD_HOST"
MQTT_PORT = 1883
MQTT_USER = "YOUR_EMQX_USERNAME"
MQTT_PASSWORD = "YOUR_EMQX_PASSWORD"
MQTT_TOPIC = "sensor/cnc/data"

# ESP32 设备信息
DEVICE_CODE = "ESP32-CNC-A1"
DEVICE_NAME = "ESP32数控机床传感器"
DEVICE_TYPE = "数控机床"
DEVICE_LOCATION = "一号车间"

# 传感器参数配置
# 格式：(参数名称, 单位, 最小阈值, 最大阈值, 是否启用告警)
SENSOR_PARAMS = [
    ("温度", "C", 0, 80, True),
    ("转速", "RPM", 800, 2000, True),
    ("振动", "mm/s", 0, 2.0, True),
    ("电流", "A", 5, 40, True),
]

# 数据采集间隔（秒）
COLLECTION_INTERVAL = 5

# 数据上报间隔（秒）
UPLOAD_INTERVAL = 30

# 缓存区最大条数（避免内存溢出）
MAX_BUFFER_SIZE = 30
