# ============================================================
# ESP32 传感器数据采集模块
# 功能：模拟传感器数据读取（实际项目中替换为真实传感器）
# 说明：支持温度、转速、振动、电流等参数模拟
# ============================================================

import urandom
from config import SENSOR_PARAMS


class SensorReader:
    """传感器数据读取器（模拟）"""
    
    def __init__(self):
        # 传感器初始值（模拟设备运行状态）
        self._base_values = {
            "温度": 65.0,      # 基础温度 65°C
            "转速": 1500.0,    # 基础转速 1500 RPM
            "振动": 0.8,       # 基础振动 0.8 mm/s
            "电流": 25.0,      # 基础电流 25A
        }
    
    def read_temperature(self):
        """
        读取温度传感器（模拟）
        返回：温度值（°C）
        """
        # 模拟温度波动：基础值 ± 5°C
        base = self._base_values["温度"]
        variation = urandom.uniform(-5.0, 5.0)
        return round(base + variation, 2)
    
    def read_speed(self):
        """
        读取转速传感器（模拟）
        返回：转速值（RPM）
        """
        # 模拟转速波动：基础值 ± 100 RPM
        base = self._base_values["转速"]
        variation = urandom.uniform(-100.0, 100.0)
        return round(base + variation, 2)
    
    def read_vibration(self):
        """
        读取振动传感器（模拟）
        返回：振动值（mm/s）
        """
        # 模拟振动波动：基础值 ± 0.3 mm/s
        base = self._base_values["振动"]
        variation = urandom.uniform(-0.3, 0.3)
        value = base + variation
        return round(max(0, value), 3)  # 振动值不能为负
    
    def read_current(self):
        """
        读取电流传感器（模拟）
        返回：电流值（A）
        """
        # 模拟电流波动：基础值 ± 3A
        base = self._base_values["电流"]
        variation = urandom.uniform(-3.0, 3.0)
        return round(base + variation, 2)
    
    def read_all(self):
        """
        读取所有传感器数据
        返回：字典 {参数名称: (值, 是否告警)}
        """
        readings = {}
        
        for param_name, unit, min_val, max_val, enable_alarm in SENSOR_PARAMS:
            # 根据参数名称调用对应的读取方法
            if param_name == "温度":
                value = self.read_temperature()
            elif param_name == "转速":
                value = self.read_speed()
            elif param_name == "振动":
                value = self.read_vibration()
            elif param_name == "电流":
                value = self.read_current()
            else:
                value = 0.0
            
            # 判断是否触发告警
            is_alarm = enable_alarm and (value < min_val or value > max_val)
            
            readings[param_name] = (value, is_alarm)
        
        return readings