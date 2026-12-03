# ============================================================
# 轻量级 Protobuf 编码器（MicroPython 兼容）
# 功能：为阿里云 Tablestore REST API 编码 BatchWriteRow 请求
# ============================================================

import ustruct

# Wire types
WIRE_VARINT = 0
WIRE_64BIT = 1
WIRE_LENGTH_DELIMITED = 2

# ColumnType 枚举
COL_INTEGER = 2
COL_STRING = 3
COL_DOUBLE = 5

# OperationType 枚举
OP_PUT = 1


def encode_varint(value):
    """编码 varint（protobuf 变长整数）"""
    result = bytearray()
    while value > 0x7f:
        result.append((value & 0x7f) | 0x80)
        value >>= 7
    result.append(value & 0x7f)
    return bytes(result)


def encode_tag(field_number, wire_type):
    """编码字段标签: (field_number << 3) | wire_type"""
    return encode_varint((field_number << 3) | wire_type)


def encode_string(field_number, value):
    """编码字符串字段 (wire type 2)"""
    if isinstance(value, str):
        value = value.encode('utf-8')
    tag = encode_tag(field_number, WIRE_LENGTH_DELIMITED)
    length = encode_varint(len(value))
    return tag + length + value


def encode_int64(field_number, value):
    """编码 int64 字段 (wire type 0)"""
    tag = encode_tag(field_number, WIRE_VARINT)
    return tag + encode_varint(value)


def encode_double(field_number, value):
    """编码 double 字段 (wire type 1, IEEE 754 little-endian)"""
    tag = encode_tag(field_number, WIRE_64BIT)
    return tag + ustruct.pack('<d', value)


def encode_message(field_number, message_bytes):
    """编码嵌套消息字段 (wire type 2)"""
    tag = encode_tag(field_number, WIRE_LENGTH_DELIMITED)
    length = encode_varint(len(message_bytes))
    return tag + length + message_bytes


def encode_bytes_field(field_number, value):
    """编码 bytes 字段 (wire type 2)"""
    tag = encode_tag(field_number, WIRE_LENGTH_DELIMITED)
    length = encode_varint(len(value))
    return tag + length + value


def encode_enum(field_number, value):
    """编码枚举字段 (wire type 0)"""
    return encode_int64(field_number, value)


def encode_column_value_int(v_int):
    """编码 ColumnValue { type: INTEGER, v_int: N }"""
    result = encode_enum(1, COL_INTEGER)
    result += encode_int64(2, v_int)
    return result


def encode_column_value_string(v_string):
    """编码 ColumnValue { type: STRING, v_string: '...' }"""
    result = encode_enum(1, COL_STRING)
    result += encode_string(2, v_string)
    return result


def encode_column_value_double(v_double):
    """编码 ColumnValue { type: DOUBLE, v_double: N }"""
    result = encode_enum(1, COL_DOUBLE)
    result += encode_double(2, v_double)
    return result


def encode_column(name, value_bytes, timestamp=None):
    """编码 Column { name, value, timestamp? }"""
    result = encode_string(1, name)
    result += encode_message(2, value_bytes)
    if timestamp is not None:
        result += encode_int64(3, timestamp)
    return result


def encode_batch_write_row(table_name, rows_data):
    """
    编码完整的 BatchWriteRowRequest。
    
    参数:
        table_name: 表名
        rows_data: [(pk_cols, attr_cols), ...]
            pk_cols:   [(name, value_bytes, ts), ...]
            attr_cols: [(name, value_bytes, ts), ...]
    
    返回: protobuf 编码的 bytes
    """
    # 编码每行数据
    rows_bytes = bytearray()
    for pk_cols, attr_cols in rows_data:
        # 序列化主键列 (repeated Column)
        pk_bytes = bytearray()
        for name, val_bytes, ts in pk_cols:
            pk_bytes += encode_column(name, val_bytes, ts)

        # 序列化属性列 (repeated Column)
        attr_bytes = bytearray()
        for name, val_bytes, ts in attr_cols:
            attr_bytes += encode_column(name, val_bytes, ts)

        # 编码 RowInBatchWriteRowRequest
        row = encode_enum(1, OP_PUT)
        row += encode_bytes_field(2, bytes(pk_bytes))
        row += encode_bytes_field(3, bytes(attr_bytes))

        rows_bytes += encode_message(2, row)

    # 编码 TableInBatchWriteRowRequest
    table = encode_string(1, table_name)
    table += bytes(rows_bytes)

    # 编码 BatchWriteRowRequest (tables 是 repeated field 1)
    return encode_message(1, table)