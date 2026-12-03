import serial
import serial.tools.list_ports
import tkinter as tk
from tkinter import ttk
import threading
import time

SERIAL_BAUD = 9600
SERIAL_PARITY = serial.PARITY_NONE
SERIAL_BYTESIZE = 8
SERIAL_STOPBITS = 1
MODBUS_ADDR = 0x02
REG_ENERGY = 0x00CC
REFRESH_INTERVAL = 1000
BG_COLOR = "#010101"

GLOW_PHASES = [
    ["#003366", "#0055aa", "#0088dd", "#aaddff"],
    ["#004488", "#0066cc", "#00aaff", "#cceeff"],
    ["#0055aa", "#0077ee", "#00bbff", "#ddeeff"],
    ["#004488", "#0066cc", "#00aaff", "#cceeff"],
]

class TransparentMonitor:
    def __init__(self, root):
        self.root = root
        self.root.title("电能监测")
        self.root.geometry("200x60+100+100")
        self.root.attributes("-topmost", True)
        self.root.overrideredirect(True)
        self.root.resizable(False, False)
        self.root.config(bg=BG_COLOR)
        self.root.wm_attributes("-transparentcolor", BG_COLOR)

        self.ser = None
        self.serial_running = False
        self.data_thread = None
        self.phase = 0
        self.energy = 0.0
        self.energy_text = "0.00"

        self.canvas = tk.Canvas(self.root, width=200, height=60,
                                bg=BG_COLOR, highlightthickness=0, bd=0)
        self.canvas.pack(fill=tk.BOTH, expand=True)

        self.glow1 = self.canvas.create_text(100, 28, text="", font=("Consolas", 21, "bold"), fill="#003366")
        self.glow2 = self.canvas.create_text(100, 28, text="", font=("Consolas", 20, "bold"), fill="#0055aa")
        self.glow3 = self.canvas.create_text(100, 28, text="", font=("Consolas", 19, "bold"), fill="#0088dd")
        self.core  = self.canvas.create_text(100, 28, text="", font=("Consolas", 18, "bold"), fill="#aaddff")

        self.gear_btn = self.canvas.create_text(190, 10, text="⚙", font=("Arial", 8), fill="#005588", anchor=tk.NE)
        self.canvas.tag_bind(self.gear_btn, "<Button-1>", self.open_settings)

        self.offset_x = 0
        self.offset_y = 0
        self.canvas.bind("<ButtonPress-1>", self.on_drag_start)
        self.canvas.bind("<B1-Motion>", self.on_drag_move)

        self.glow_loop()

    def on_drag_start(self, event):
        self.offset_x = event.x
        self.offset_y = event.y

    def on_drag_move(self, event):
        x = self.root.winfo_x() + (event.x - self.offset_x)
        y = self.root.winfo_y() + (event.y - self.offset_y)
        self.root.geometry(f"+{x}+{y}")

    def open_settings(self, event):
        win = tk.Toplevel(self.root)
        win.title("设置")
        win.geometry("300x180")
        win.resizable(False, False)

        tk.Label(win, text="串口：").pack(pady=(10, 2))
        self.cbx_port = tk.ttk.Combobox(win, width=20)
        self.cbx_port.pack(pady=2)

        tk.Button(win, text="刷新串口", command=lambda: self.refresh_ports(win)).pack(pady=5)

        self.btn_conn = tk.Button(win, text="连接",
                                 bg="#00aa00" if not self.serial_running else "#aa0000",
                                 fg="white", command=lambda: self.toggle_conn(win))
        self.btn_conn.pack(pady=(10, 2), fill=tk.X, padx=20)

        tk.Button(win, text="退出程序", bg="#aa0000", fg="white",
                  command=self.close_all).pack(pady=2, fill=tk.X, padx=20)

        self.refresh_ports(win)

    def refresh_ports(self, parent):
        ports = serial.tools.list_ports.comports()
        port_list = [p.device for p in ports]
        self.cbx_port["values"] = port_list
        if port_list:
            self.cbx_port.current(0)

    def toggle_conn(self, parent):
        if not self.serial_running:
            port = self.cbx_port.get()
            if not port:
                return
            try:
                self.ser = serial.Serial(
                    port=port,
                    baudrate=SERIAL_BAUD,
                    bytesize=SERIAL_BYTESIZE,
                    parity=SERIAL_PARITY,
                    stopbits=SERIAL_STOPBITS,
                    timeout=0.3
                )
                self.serial_running = True
                self.btn_conn.config(text="断开", bg="#aa0000")
                parent.after(100, parent.destroy)
                self.data_thread = threading.Thread(target=self.serial_loop, daemon=True)
                self.data_thread.start()
            except Exception as e:
                print(f"连接失败: {e}")
        else:
            self.serial_running = False
            if self.ser:
                self.ser.close()
                self.ser = None
            self.btn_conn.config(text="连接", bg="#00aa00")

    def modbus_crc(self, data: bytes) -> bytes:
        crc = 0xFFFF
        poly = 0xA001
        for b in data:
            crc ^= b
            for _ in range(8):
                if crc & 0x0001:
                    crc = (crc >> 1) ^ poly
                else:
                    crc >>= 1
        return crc.to_bytes(2, byteorder="little")

    def read_modbus_reg(self, addr: int, reg_start: int, reg_cnt: int) -> list:
        send_buf = bytes([addr, 0x03])
        send_buf += reg_start.to_bytes(2, "big")
        send_buf += reg_cnt.to_bytes(2, "big")
        send_buf += self.modbus_crc(send_buf)
        self.ser.write(send_buf)
        time.sleep(0.08)
        recv = self.ser.read(100)
        if len(recv) < 5:
            return []
        data_len = recv[2]
        reg_data = recv[3:3 + data_len]
        regs = []
        for i in range(0, len(reg_data), 2):
            reg_val = int.from_bytes(reg_data[i:i + 2], byteorder="big")
            regs.append(reg_val)
        return regs

    def serial_loop(self):
        while self.serial_running:
            try:
                regs = self.read_modbus_reg(MODBUS_ADDR, REG_ENERGY, 2)
                if len(regs) >= 2:
                    self.energy = (regs[1] << 16 | regs[0]) / 1000.0
                    self.energy_text = f"{self.energy:.2f}"
                    self.root.after(0, self.update_display)
            except Exception as e:
                print(f"读取异常: {e}")
            time.sleep(REFRESH_INTERVAL / 1000)

    def update_display(self):
        for item in [self.glow1, self.glow2, self.glow3, self.core]:
            self.canvas.itemconfig(item, text=self.energy_text)

    def glow_loop(self):
        colors = GLOW_PHASES[self.phase]
        self.phase = (self.phase + 1) % len(GLOW_PHASES)
        self.canvas.itemconfig(self.glow1, fill=colors[0])
        self.canvas.itemconfig(self.glow2, fill=colors[1])
        self.canvas.itemconfig(self.glow3, fill=colors[2])
        self.canvas.itemconfig(self.core,  fill=colors[3])
        delay = 150 if self.serial_running else 800
        self.root.after(delay, self.glow_loop)

    def close_all(self):
        self.serial_running = False
        if self.ser:
            self.ser.close()
        self.root.destroy()

if __name__ == "__main__":
    root = tk.Tk()
    app = TransparentMonitor(root)
    root.protocol("WM_DELETE_WINDOW", app.close_all)
    root.mainloop()