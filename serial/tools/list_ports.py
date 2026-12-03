try:
    from .list_ports_windows import comports
except ImportError:
    from serial.tools.list_ports_windows import comports