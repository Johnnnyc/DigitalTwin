# ============================================================
# MQTT 客户端（MicroPython 兼容）
# 功能：连接 EMQX Cloud，上报 JSON 数据
# ============================================================

import usocket
import ustruct
import utime
from config import *


class MQTTClient:
    """轻量级 MQTT 客户端（仅支持 QoS 0 发布）"""

    def __init__(self, broker, port, user, password, topic):
        self.broker = broker
        self.port = port
        self.user = user
        self.password = password
        self.topic = topic
        self.sock = None
        self.client_id = DEVICE_CODE

    def _varint_encode(self, value):
        """MQTT 变长头部编码"""
        buf = bytearray()
        while True:
            byte = value % 128
            value //= 128
            if value > 0:
                byte |= 0x80
            buf.append(byte)
            if value == 0:
                break
        return bytes(buf)

    def _send_packet(self, pkt_type, payload):
        """发送 MQTT 数据包"""
        header = ustruct.pack('!B', pkt_type) + self._varint_encode(len(payload))
        self.sock.write(header + payload)

    def _recv_packet(self):
        """接收 MQTT 数据包"""
        header = self.sock.read(2)
        if not header or len(header) < 2:
            return None, None
        pkt_type = header[0] >> 4
        remaining = header[1]
        data = self.sock.read(remaining) if remaining > 0 else b''
        return pkt_type, data

    def connect(self):
        """连接 MQTT Broker"""
        print("正在连接 MQTT: {}".format(self.broker))
        addr = usocket.getaddrinfo(self.broker, self.port)[0][-1]
        self.sock = usocket.socket()
        self.sock.settimeout(10)
        self.sock.connect(addr)

        # CONNECT 包
        client_id = self.client_id.encode()
        username = self.user.encode() if self.user else b''
        password = self.password.encode() if self.password else b''

        # 可变头部：协议名 + 级别 + 标志位 + KeepAlive
        proto = b'\x00\x04MQTT\x04\x02\x00\x3c'

        # Payload
        payload = bytearray()
        payload += ustruct.pack('!H', len(client_id)) + client_id
        if username:
            payload += ustruct.pack('!H', len(username)) + username
        if password:
            payload += ustruct.pack('!H', len(password)) + password

        self._send_packet(0x10, bytes(proto) + bytes(payload))

        # 等待 CONNACK
        pkt_type, data = self._recv_packet()
        if pkt_type == 0x20 and data and data[1] == 0:
            print("MQTT 连接成功")
            return True
        else:
            print("MQTT 连接失败，返回码: {}".format(data[1] if data else '无'))
            return False

    def publish(self, payload_bytes):
        """发布消息（QoS 0）"""
        topic = self.topic.encode()
        pkt = ustruct.pack('!H', len(topic)) + topic + payload_bytes
        self._send_packet(0x30, bytes(pkt))

    def disconnect(self):
        """断开连接"""
        if self.sock:
            self._send_packet(0xe0, b'')
            self.sock.close()
            self.sock = None