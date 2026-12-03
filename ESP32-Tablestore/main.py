# ============================================================
# ESP32 数据采集主程序
# 架构：ESP32 → EMQX Cloud → 数据集成 → Tablestore
# 对应上位机项目：数控机床CNC-A1的设备参数
# ============================================================

import network
import utime
import ujson
import ntptime
from config import *
from tablestore_client import MQTTClient
from sensor import SensorReader


class ESP32DataCollector:
    """ESP32数据采集器"""
    
    def __init__(self):
        self.wifi = None
        self.mqtt = None
        self.sensor = SensorReader()
        self.data_buffer = []  # 数据缓存区 [(timestamp, readings), ...]
        self.last_upload_time = 0
    
    def connect_wifi(self):
        """连接WiFi网络"""
        print("\n=== 连接WiFi ===")
        print("SSID:", WIFI_SSID)
        
        self.wifi = network.WLAN(network.STA_IF)
        
        # 先完全关闭WiFi以重置状态（避免软重启后状态异常）
        if self.wifi.active():
            self.wifi.disconnect()
            self.wifi.active(False)
            utime.sleep_ms(500)
        
        # 激活WiFi
        self.wifi.active(True)
        utime.sleep_ms(300)
        
        # 检查是否已连接
        if self.wifi.isconnected():
            print("WiFi已连接")
            print("IP地址:", self.wifi.ifconfig()[0])
            return True
        
        # 扫描可用网络，确认目标SSID是否存在
        print("正在扫描网络...")
        try:
            networks = self.wifi.scan()
            found = False
            for nw in networks:
                ssid = nw[0].decode("utf-8")
                rssi = nw[3]
                if ssid == WIFI_SSID:
                    found = True
                    print("  找到目标网络: {} (信号: {}dBm)".format(ssid, rssi))
                elif ssid:
                    print("  {} (信号: {}dBm)".format(ssid, rssi))
            if not found:
                print("警告: 未扫描到目标SSID '{}'，但仍尝试连接...".format(WIFI_SSID))
        except Exception as e:
            print("扫描失败:", e)
        
        # 开始连接
        print("正在连接...")
        self.wifi.connect(WIFI_SSID, WIFI_PASSWORD)
        
        # 等待连接（最多15秒，显示状态变化）
        timeout = 15
        last_status = -1
        while timeout > 0:
            status = self.wifi.status()
            if status != last_status:
                last_status = status
                status_names = {
                    network.STAT_IDLE: "空闲",
                    network.STAT_CONNECTING: "连接中",
                    network.STAT_WRONG_PASSWORD: "密码错误",
                    network.STAT_NO_AP_FOUND: "未找到AP",
                    network.STAT_CONNECT_FAIL: "连接失败",
                    network.STAT_GOT_IP: "已获取IP",
                }
                print("\n状态: {}".format(status_names.get(status, "未知({})".format(status))))
            
            if self.wifi.isconnected():
                print("\nWiFi连接成功!")
                print("IP地址:", self.wifi.ifconfig()[0])
                return True
            
            if status in (network.STAT_WRONG_PASSWORD, network.STAT_NO_AP_FOUND, network.STAT_CONNECT_FAIL):
                print("连接终止，状态码: {}".format(status))
                return False
            
            print(".", end="")
            utime.sleep(1)
            timeout -= 1
        
        print("\nWiFi连接超时")
        return False
    
    def connect_mqtt(self):
        """连接EMQX Cloud MQTT"""
        print("\n=== 连接EMQX Cloud ===")
        self.mqtt = MQTTClient(MQTT_BROKER, MQTT_PORT, MQTT_USER, MQTT_PASSWORD, MQTT_TOPIC)
        return self.mqtt.connect()
    
    def check_wifi(self):
        """检查WiFi连接状态，断开时重连"""
        if self.wifi is None or not self.wifi.isconnected():
            print("\nWiFi断开，正在重连...")
            return self.connect_wifi()
        return True
    
    def collect_data(self):
        """
        采集传感器数据
        返回：(timestamp, [(参数名称, 值, 是否告警), ...])
        """
        print("\n--- 采集传感器数据 ---")
        timestamp = utime.time()
        readings = self.sensor.read_all()
        
        collected = []
        for param_name, (value, is_alarm) in readings.items():
            alarm_str = " [告警]" if is_alarm else ""
            print("  {}: {}{}".format(param_name, value, alarm_str))
            collected.append((param_name, value, is_alarm))
        
        return (timestamp, collected)
    
    def buffer_data(self, collected_data):
        """
        将采集的数据添加到缓存区，超过 MAX_BUFFER_SIZE 时自动丢弃最旧数据
        参数：collected_data - (timestamp, [(参数名称, 值, 是否告警), ...])
        """
        self.data_buffer.append(collected_data)
        if len(self.data_buffer) > MAX_BUFFER_SIZE:
            dropped = len(self.data_buffer) - MAX_BUFFER_SIZE
            self.data_buffer = self.data_buffer[dropped:]
            print("缓存区满，丢弃{}条旧数据".format(dropped))
    
    def upload_data(self):
        """通过 MQTT 批量上报数据到 EMQX Cloud"""
        if not self.data_buffer:
            return
        
        print("\n=== 上报数据到EMQX ===")
        print("待上报数据: {}条".format(len(self.data_buffer)))
        
        try:
            # 构建 JSON 批量上报格式
            payload = {
                "device": DEVICE_CODE,
                "location": DEVICE_LOCATION,
                "records": []
            }
            for timestamp, readings in self.data_buffer:
                record = {"ts": timestamp, "data": {}}
                for param_name, value, is_alarm in readings:
                    record["data"][param_name] = {
                        "value": value,
                        "alarm": 1 if is_alarm else 0
                    }
                payload["records"].append(record)
            
            json_bytes = ujson.dumps(payload).encode('utf-8')
            print("JSON大小: {}字节".format(len(json_bytes)))
            
            self.mqtt.publish(json_bytes)
            print("MQTT上报成功")
            self.data_buffer.clear()
            
        except Exception as e:
            print("上报失败:", e)
            print("数据保留在缓存区")
    
    def run(self):
        """主运行循环"""
        print("\n" + "=" * 50)
        print("ESP32 数据采集系统 (EMQX → Tablestore)")
        print("设备: {} ({})".format(DEVICE_NAME, DEVICE_CODE))
        print("位置: {}".format(DEVICE_LOCATION))
        print("=" * 50)
        
        # 连接WiFi
        if not self.connect_wifi():
            print("无法连接网络，系统退出")
            return
        
        # 同步NTP时间
        print("\n=== 同步时间 ===")
        try:
            ntptime.settime()
            print("NTP同步成功:", utime.localtime())
        except Exception as e:
            print("NTP同步失败:", e)
        
        # 连接MQTT
        if not self.connect_mqtt():
            print("无法连接MQTT，系统退出")
            return
        
        print("\n=== 开始数据采集 ===")
        print("采集间隔: {}秒".format(COLLECTION_INTERVAL))
        print("上报间隔: {}秒".format(UPLOAD_INTERVAL))
        
        last_collection_time = 0
        
        while True:
            try:
                current_time = utime.time()
                
                # 检查WiFi连接
                if not self.check_wifi():
                    utime.sleep(5)
                    continue
                
                # 数据采集
                if current_time - last_collection_time >= COLLECTION_INTERVAL:
                    collected = self.collect_data()
                    self.buffer_data(collected)
                    last_collection_time = current_time
                
                # 数据上报
                if current_time - self.last_upload_time >= UPLOAD_INTERVAL:
                    self.upload_data()
                    self.last_upload_time = current_time
                
                # 短暂休眠
                utime.sleep(1)
                
            except KeyboardInterrupt:
                print("\n\n系统停止")
                if self.data_buffer:
                    self.upload_data()
                if self.mqtt:
                    self.mqtt.disconnect()
                break
            except Exception as e:
                print("\n发生错误:", e)
                utime.sleep(5)


# 程序入口
if __name__ == "__main__":
    collector = ESP32DataCollector()
    collector.run()