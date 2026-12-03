using DigitalTwin.Api.Models;
using System.Data;

namespace DigitalTwin.Api.Services;

public class OpcUaConfigService
{
    private readonly ILogger<OpcUaConfigService> _logger;
    private readonly string _configFilePath;
    private List<OpcUaEndpointConfig> _endpointConfigs = new();

    public OpcUaConfigService(ILogger<OpcUaConfigService> logger, string configFilePath)
    {
        _logger = logger;
        _configFilePath = configFilePath;
    }

    public List<OpcUaEndpointConfig> EndpointConfigs => _endpointConfigs;

    public Dictionary<int, OpcUaEndpointConfig> GetStationConfigMapping()
    {
        return _endpointConfigs
            .Where(c => c.Enabled)
            .ToDictionary(c => c.Id, c => c);
    }

    public Dictionary<int, OpcUaEndpointConfig> GetStationConfigMappingByType(string type)
    {
        return _endpointConfigs
            .Where(c => c.Enabled && !string.IsNullOrEmpty(c.StationName) && c.StationName.Contains(type))
            .ToDictionary(c => c.Id, c => c);
    }

    public Task<bool> LoadConfigAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(_configFilePath))
            {
                _logger.LogWarning("配置文件不存在: {FilePath}", _configFilePath);
                return Task.FromResult(false);
            }

            _endpointConfigs.Clear();

            var dataTable = ReadExcelFile(_configFilePath);
            if (dataTable == null || dataTable.Rows.Count == 0)
            {
                _logger.LogWarning("Excel文件为空或读取失败");
                return Task.FromResult(false);
            }

            foreach (DataRow row in dataTable.Rows)
            {
                try
                {
                    var config = new OpcUaEndpointConfig
                    {
                        Id = GetIntValue(row, "序号", "Id"),
                        StationName = GetStringValue(row, "站点名称", "StationName"),
                        EndpointUrl = GetStringValue(row, "服务器地址", "EndpointUrl"),
                        Username = GetStringValue(row, "用户名", "Username"),
                        Password = GetStringValue(row, "密码", "Password"),
                        NodeId = GetStringValue(row, "节点ID", "NodeId"),
                        Type = GetStringValue(row, "类型", "Type"),
                        Enabled = GetBoolValue(row, "使能", "Enabled")
                    };

                    if (config.Id > 0)
                    {
                        _endpointConfigs.Add(config);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "解析配置行失败");
                }
            }

            _logger.LogInformation("成功加载 {Count} 个OPC UA端点配置", _endpointConfigs.Count);
            return Task.FromResult(_endpointConfigs.Count > 0);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "加载配置文件失败");
            return Task.FromResult(false);
        }
    }

    private DataTable? ReadExcelFile(string filePath)
    {
        try
        {
            var dataTable = new DataTable();

            using var conn = new System.Data.OleDb.OleDbConnection(
                $"Provider=Microsoft.ACE.OLEDB.12.0;Data Source={filePath};Extended Properties=\"Excel 12.0 Xml;HDR=YES;IMEX=1\";");
            conn.Open();

            var sheets = conn.GetOleDbSchemaTable(System.Data.OleDb.OleDbSchemaGuid.Tables, new object[] { null, null, null, "TABLE" });
            if (sheets == null || sheets.Rows.Count == 0)
            {
                return null;
            }

            var firstSheet = sheets.Rows[0]["TABLE_NAME"].ToString();
            if (string.IsNullOrEmpty(firstSheet))
            {
                return null;
            }

            var adapter = new System.Data.OleDb.OleDbDataAdapter($"SELECT * FROM [{firstSheet}]", conn);
            adapter.Fill(dataTable);

            return dataTable;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "读取Excel文件失败");
            return null;
        }
    }

    private int GetIntValue(DataRow row, string cnName, string enName)
    {
        var value = row[cnName] ?? row[enName];
        if (value != null && int.TryParse(value.ToString(), out int result))
        {
            return result;
        }
        return 0;
    }

    private string GetStringValue(DataRow row, string cnName, string enName)
    {
        var value = row[cnName] ?? row[enName];
        return value?.ToString() ?? string.Empty;
    }

    private bool GetBoolValue(DataRow row, string cnName, string enName)
    {
        var value = row[cnName] ?? row[enName];
        if (value != null)
        {
            if (bool.TryParse(value.ToString(), out bool result))
            {
                return result;
            }
            if (int.TryParse(value.ToString(), out int intValue))
            {
                return intValue != 0;
            }
        }
        return true;
    }

    public OpcUaEndpointConfig? GetConfigById(int id)
    {
        return _endpointConfigs.FirstOrDefault(c => c.Id == id && c.Enabled);
    }

    public OpcUaEndpointConfig? GetConfigByStationName(string stationName)
    {
        return _endpointConfigs.FirstOrDefault(c => c.StationName == stationName && c.Enabled);
    }
}