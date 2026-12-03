import ctypes
from ctypes import wintypes
from serial.win32 import (
    kernel32, GENERIC_READ, GENERIC_WRITE, OPEN_EXISTING,
    INVALID_HANDLE_VALUE, DCB, COMMTIMEOUTS, OVERLAPPED,
    DTR_CONTROL_ENABLE, RTS_CONTROL_ENABLE, PURGE_RXCLEAR, PURGE_TXCLEAR,
    FILE_FLAG_OVERLAPPED, CommTimeout, ERROR_IO_PENDING,
)
from serial.serialutil import (
    PARITY_NONE, PARITY_EVEN, PARITY_ODD, PARITY_MARK, PARITY_SPACE,
    STOPBITS_ONE, STOPBITS_ONE_POINT_FIVE, STOPBITS_TWO,
    FIVEBITS, SIXBITS, SEVENBITS, EIGHTBITS,
)

class Serial:
    def __init__(self, port=None, baudrate=9600, bytesize=EIGHTBITS,
                 parity=PARITY_NONE, stopbits=STOPBITS_ONE, timeout=None,
                 write_timeout=None, **kwargs):
        self.port = port
        self.baudrate = baudrate
        self.bytesize = bytesize
        self.parity = parity
        self.stopbits = stopbits
        self.timeout = timeout
        self.write_timeout = write_timeout
        self._port_handle = None
        self._overlapped_read = OVERLAPPED()
        self._overlapped_write = OVERLAPPED()
        self.is_open = False

        if port is not None:
            self.open()

    def open(self):
        if self.is_open:
            return

        port_name = self.port
        if not port_name.startswith('\\\\.\\'):
            port_name = '\\\\.\\' + port_name

        self._port_handle = kernel32.CreateFileW(
            port_name,
            GENERIC_READ | GENERIC_WRITE,
            0,
            None,
            OPEN_EXISTING,
            FILE_FLAG_OVERLAPPED,
            None
        )

        if self._port_handle == INVALID_HANDLE_VALUE:
            raise Exception(f"无法打开串口 {self.port}")

        self._reconfigure_port()
        self.is_open = True

    def _reconfigure_port(self):
        dcb = DCB()
        dcb.DCBlength = ctypes.sizeof(DCB)
        if not kernel32.GetCommState(self._port_handle, ctypes.byref(dcb)):
            raise Exception("GetCommState 失败")

        dcb.BaudRate = self.baudrate
        dcb.ByteSize = self.bytesize

        parity_map = {
            PARITY_NONE: 0, PARITY_EVEN: 2, PARITY_ODD: 1,
            PARITY_MARK: 3, PARITY_SPACE: 4,
        }
        stopbits_map = {
            STOPBITS_ONE: 0, STOPBITS_ONE_POINT_FIVE: 1, STOPBITS_TWO: 2,
        }

        dcb.Parity = parity_map.get(self.parity, 0)
        dcb.StopBits = stopbits_map.get(self.stopbits, 0)
        dcb.fDtrControl = DTR_CONTROL_ENABLE
        dcb.fRtsControl = RTS_CONTROL_ENABLE

        if not kernel32.SetCommState(self._port_handle, ctypes.byref(dcb)):
            raise Exception("SetCommState 失败")

        CommTimeout(self._port_handle, self.timeout)

    def close(self):
        if self._port_handle is not None:
            kernel32.CloseHandle(self._port_handle)
            self._port_handle = None
        self.is_open = False

    def write(self, data):
        if not self.is_open:
            raise Exception("串口未打开")
        if isinstance(data, str):
            data = data.encode()
        n = wintypes.DWORD()
        kernel32.WriteFile(self._port_handle, data, len(data), ctypes.byref(n), None)
        return n.value

    def read(self, size=1):
        if not self.is_open:
            raise Exception("串口未打开")
        buf = ctypes.create_string_buffer(size)
        n = wintypes.DWORD()

        if self.timeout is None:
            kernel32.ReadFile(self._port_handle, buf, size, ctypes.byref(n), None)
        else:
            ov = OVERLAPPED()
            kernel32.ReadFile(self._port_handle, buf, size, None, ctypes.byref(ov))
            ms = int(self.timeout * 1000) if self.timeout > 0 else 1
            if kernel32.WaitForSingleObject(self._port_handle, ms) == 0xFFFFFFFF:
                kernel32.CancelIo(self._port_handle)
                return b''
            kernel32.GetOverlappedResult(self._port_handle, ctypes.byref(ov), ctypes.byref(n), False)

        return buf.raw[:n.value]

    def in_waiting(self):
        from serial.win32 import COMSTAT
        errors = wintypes.DWORD()
        cstat = COMSTAT()
        kernel32.ClearCommError(self._port_handle, ctypes.byref(errors), ctypes.byref(cstat))
        return cstat.cbInQue

    def flush(self):
        kernel32.PurgeComm(self._port_handle, PURGE_RXCLEAR | PURGE_TXCLEAR)

    def __del__(self):
        self.close()