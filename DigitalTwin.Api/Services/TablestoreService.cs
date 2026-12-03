// ============================================================
// 阿里云Tablestore数据存储服务
// 功能：管理Tablestore表结构，提供单条/批量数据写入能力
// 表结构：DeviceCode(设备编码) + ParameterName(参数名) + Timestamp(时间戳) 作为联合主键
// ============================================================

using Aliyun.OTS;
using Aliyun.OTS.DataModel;
using Aliyun.OTS.Request;
using Aliyun.OTS.Response;
using DigitalTwin.Api.Models;
using Microsoft.Extensions.Configuration;

namespace DigitalTwin.Api.Services;

public class TablestoreService
{
    private OTSClient? _otsClient;              // 阿里云Tablestore客户端（延迟初始化）
    private readonly string _tableName;         // 数据表名称
    private readonly string _endpoint;
    private readonly string _accessKeyId;
    private readonly string _accessKeySecret;
    private readonly string _instanceName;
    private readonly ILogger<TablestoreService> _logger;
    private bool _initialized = false;
    private readonly object _lock = new();
    private readonly bool _enabled;
    private DateTime _disabledUntil = DateTime.MinValue;

    public TablestoreService(IConfiguration configuration, ILogger<TablestoreService> logger)
    {
        _logger = logger;
        _tableName = configuration["Tablestore:TableName"] ?? "DeviceParameterData";
        _endpoint = configuration["Tablestore:Endpoint"] ?? "https://SQLtabledata.cn-hangzhou.ots.aliyuncs.com";
        _accessKeyId = configuration["Tablestore:AccessKeyId"] ?? "";
        _accessKeySecret = configuration["Tablestore:AccessKeySecret"] ?? "";
        _instanceName = configuration["Tablestore:InstanceName"] ?? "SQLtabledata";
        _enabled = configuration.GetValue<bool?>("Tablestore:Enabled") ?? false;

        if (!_enabled)
        {
            _logger.LogWarning("Tablestore 已在配置中禁用（Tablestore:Enabled=false），数据仅写入本地数据库");
        }
    }

    private void EnsureInitialized()
    {
        if (_initialized) return;
        lock (_lock)
        {
            if (_initialized) return;
            try
            {
                var config = new OTSClientConfig(_endpoint, _accessKeyId, _accessKeySecret, _instanceName);
                _otsClient = new OTSClient(config);
                InitializeTable();
                _initialized = true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Tablestore 初始化失败，将跳过写入操作");
                _initialized = true;
            }
        }
    }

    /// <summary>
    /// 初始化数据表：检查表是否存在，不存在则创建
    /// </summary>
    private void InitializeTable()
    {
        try
        {
            var request = new DescribeTableRequest(_tableName);
            _otsClient.DescribeTable(request);
            _logger.LogInformation("Tablestore 表 {Table} 已存在", _tableName);
        }
        catch
        {
            CreateTable();
        }
    }

    /// <summary>
    /// 创建数据表
    /// 主键设计：DeviceCode(字符串) + ParameterName(字符串) + Timestamp(长整型时间戳)
    /// 这种设计支持按设备、参数、时间范围进行高效查询
    /// </summary>
    private void CreateTable()
    {
        // 定义联合主键结构
        var primaryKeySchema = new PrimaryKeySchema();
        primaryKeySchema.Add("DeviceCode", ColumnValueType.String);      // 设备编码
        primaryKeySchema.Add("ParameterName", ColumnValueType.String);   // 参数名称
        primaryKeySchema.Add("Timestamp", ColumnValueType.Integer);      // 数据时间戳（毫秒）

        var tableMeta = new TableMeta(_tableName, primaryKeySchema);

        // 设置预留读写容量为0（按量付费模式）
        var reservedThroughput = new CapacityUnit(0, 0);

        var request = new CreateTableRequest(tableMeta, reservedThroughput);

        try
        {
            _otsClient.CreateTable(request);
            _logger.LogInformation("Tablestore 表 {Table} 创建成功", _tableName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "创建 Tablestore 表失败");
        }
    }

    /// <summary>
    /// 写入单条数据点
    /// </summary>
    /// <param name="device">设备信息</param>
    /// <param name="param">参数定义</param>
    /// <param name="value">参数值</param>
    /// <param name="isAlarm">是否触发告警</param>
    public void WriteDataPoint(Device device, DeviceParameter param, double value, bool isAlarm)
    {
        if (!_enabled) return;

        if (_disabledUntil > DateTime.UtcNow) return;

        EnsureInitialized();
        if (_otsClient == null) return;
        try
        {
            // 构建主键：设备编码 + 参数名 + 当前时间戳
            var primaryKey = new PrimaryKey();
            primaryKey.Add("DeviceCode", new ColumnValue(device.Code));
            primaryKey.Add("ParameterName", new ColumnValue(param.Name));
            primaryKey.Add("Timestamp", new ColumnValue(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));

            // 构建属性列：参数值和告警状态
            var attributeColumns = new AttributeColumns();
            attributeColumns.Add("Value", new ColumnValue(value));
            attributeColumns.Add("IsAlarm", new ColumnValue(isAlarm));

            // 忽略行存在性检查（无论行是否存在都写入）
            var condition = new Condition(RowExistenceExpectation.IGNORE);

            var request = new PutRowRequest(_tableName, condition, primaryKey, attributeColumns);
            _otsClient.PutRow(request);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "写入 Tablestore 失败: {Device} {Param}", device.Code, param.Name);
        }
    }

    /// <summary>
    /// 批量写入数据点（提高写入效率）
    /// </summary>
    /// <param name="dataPoints">数据点列表</param>
    public void WriteBatch(List<(Device device, DeviceParameter param, double value, bool isAlarm)> dataPoints)
    {
        if (!_enabled) return;

        if (_disabledUntil > DateTime.UtcNow) return;

        EnsureInitialized();
        if (_otsClient == null) return;
        try
        {
            var rowChanges = new RowChanges(_tableName);

            foreach (var (device, param, value, isAlarm) in dataPoints)
            {
                // 构建每行的主键和属性
                var primaryKey = new PrimaryKey();
                primaryKey.Add("DeviceCode", new ColumnValue(device.Code));
                primaryKey.Add("ParameterName", new ColumnValue(param.Name));
                primaryKey.Add("Timestamp", new ColumnValue(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));

                var attributeColumns = new AttributeColumns();
                attributeColumns.Add("Value", new ColumnValue(value));
                attributeColumns.Add("IsAlarm", new ColumnValue(isAlarm));

                var condition = new Condition(RowExistenceExpectation.IGNORE);
                rowChanges.AddPut(condition, primaryKey, attributeColumns);
            }

            var batchRequest = new BatchWriteRowRequest();
            batchRequest.Add(_tableName, rowChanges);

            var response = _otsClient.BatchWriteRow(batchRequest);

            // 检查是否有部分写入失败
            if (!response.IsAllSucceed)
            {
                _logger.LogWarning("Tablestore 批量写入部分失败");
            }
        }
        catch (Exception ex)
        {
            _disabledUntil = DateTime.UtcNow.AddMinutes(5);
            _logger.LogWarning("Tablestore 批量写入失败，已暂停写入 5 分钟: {Error}", ex.Message);
        }
    }
}