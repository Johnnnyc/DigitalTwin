using DigitalTwin.Api.Models;
using HslCommunication;
using HslCommunication.Core;
using HslCommunication.ModBus;
using HslCommunication.Profinet.Melsec;
using HslCommunication.Profinet.Siemens;

namespace DigitalTwin.Api.Services;

public class PlcCommunicationService : IDisposable
{
    private readonly Dictionary<Guid, IReadWriteNet> _connections = new();
    private readonly ILogger<PlcCommunicationService> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public PlcCommunicationService(ILogger<PlcCommunicationService> logger)
    {
        _logger = logger;
    }

    public async Task<Dictionary<string, double>> ReadParametersAsync(Device device, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, double>();

        if (device.Protocol == PlcProtocol.ModbusRtu)
            return result;

        var net = await GetOrCreateConnectionAsync(device, cancellationToken);

        if (net == null)
            return result;

        foreach (var param in device.Parameters)
        {
            if (string.IsNullOrWhiteSpace(param.RegisterAddress))
                continue;

            try
            {
                var value = await ReadRegisterAsync(net, param, cancellationToken);
                if (value != null)
                    result[param.Name] = value.Content;
            }
            catch (OperationCanceledException)
            {
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("读取失败 {Device}({Code}) {Param} {Addr}: {Error}",
                    device.Name, device.Code, param.Name, param.RegisterAddress, ex.Message);
            }
        }

        return result;
    }

    private async Task<IReadWriteNet?> GetOrCreateConnectionAsync(Device device, CancellationToken cancellationToken = default)
    {
        if (device.Protocol == PlcProtocol.ModbusRtu)
            return null;

        if (_connections.TryGetValue(device.Id, out var existing))
            return existing;

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_connections.TryGetValue(device.Id, out var doubleCheck))
                return doubleCheck;

            var net = CreateConnection(device);
            if (net == null)
                return null;

            _connections[device.Id] = net;
            _logger.LogInformation("PLC 连接已创建 {Device}({Code}) {Protocol} {Ip}:{Port}",
                device.Name, device.Code, device.Protocol, device.IpAddress, device.Port);
            return net;
        }
        finally
        {
            _lock.Release();
        }
    }

    private IReadWriteNet? CreateConnection(Device device)
    {
        return device.Protocol switch
        {
            PlcProtocol.ModbusTcp => new ModbusTcpNet(device.IpAddress, device.Port, device.SlaveId),
            PlcProtocol.SiemensS7 => new SiemensS7Net(SiemensPLCS.S1200, device.IpAddress),
            PlcProtocol.MitsubishiMc => new MelsecMcAsciiNet(device.IpAddress, device.Port),
            _ => null
        };
    }

    private async Task<OperateResult<double>> ReadRegisterAsync(IReadWriteNet net, DeviceParameter param, CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(2));

        return param.DataType switch
        {
            PlcDataType.Int16 => await ReadAndConvertAsync(() => net.ReadInt16(param.RegisterAddress), cts.Token),
            PlcDataType.UInt16 => await ReadAndConvertAsync(() => net.ReadUInt16(param.RegisterAddress), cts.Token),
            PlcDataType.Int32 => await ReadAndConvertAsync(() => net.ReadInt32(param.RegisterAddress), cts.Token),
            PlcDataType.UInt32 => await ReadAndConvertAsync(() => net.ReadUInt32(param.RegisterAddress), cts.Token),
            PlcDataType.Float32 => await ReadAndConvertAsync(() => net.ReadFloat(param.RegisterAddress), cts.Token),
            PlcDataType.Bool => await ReadBoolAsync(net, param.RegisterAddress, cts.Token),
            _ => new OperateResult<double>("不支持的数据类型")
        };
    }

    private async Task<OperateResult<double>> ReadAndConvertAsync<T>(Func<OperateResult<T>> readFunc, CancellationToken cancellationToken) where T : struct
    {
        try
        {
            var result = await Task.Run(readFunc, cancellationToken);
            return result.IsSuccess
                ? OperateResult.CreateSuccessResult(Convert.ToDouble(result.Content))
                : new OperateResult<double>(result.Message);
        }
        catch (OperationCanceledException)
        {
            return new OperateResult<double>("读取超时");
        }
    }

    private async Task<OperateResult<double>> ReadBoolAsync(IReadWriteNet net, string address, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await Task.Run(() => net.ReadInt16(address), cancellationToken);
            if (!result.IsSuccess)
                return new OperateResult<double>(result.Message);
            return OperateResult.CreateSuccessResult(result.Content != 0 ? 1.0 : 0.0);
        }
        catch (OperationCanceledException)
        {
            return new OperateResult<double>("读取超时");
        }
    }

    public async Task DisconnectDeviceAsync(Guid deviceId)
    {
        await _lock.WaitAsync();
        try
        {
            if (_connections.TryGetValue(deviceId, out var net))
            {
                if (net is IDisposable disposable)
                    disposable.Dispose();
                _connections.Remove(deviceId);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose()
    {
        foreach (var net in _connections.Values)
        {
            if (net is IDisposable disposable)
                disposable.Dispose();
        }
        _connections.Clear();
    }
}