using DigitalTwin.Api.Data;
using DigitalTwin.Api.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DigitalTwin.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class DevicesController : ControllerBase
{
    private readonly AppDbContext _db;

    public DevicesController(AppDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var devices = await _db.Devices
            .Include(d => d.Parameters)
            .OrderBy(d => d.Code)
            .ToListAsync();

        return Ok(devices.Select(d => new
        {
            d.Id,
            d.Name,
            d.Code,
            d.Type,
            d.Location,
            Status = d.Status.ToString(),
            Protocol = d.Protocol.ToString(),
            d.IpAddress,
            d.Port,
            d.SlaveId,
            d.CreatedAt,
            d.LastUpdated,
            Parameters = d.Parameters.OrderBy(p =>
                            p.Name.Contains("班产") ? 1 :
                            p.Name.Contains("总产") ? 2 :
                            p.Name.Contains("更换电极") ? 3 :
                            p.Name.Contains("定位销") ? 4 :
                            p.Name.Contains("焊点") ? 5 :
                            p.Name.Contains("温度") ? 6 :
                            p.Name.Contains("湿度") ? 7 :
                            99
                        ).Select(p => new
            {
                p.Id,
                p.Name,
                p.Unit,
                p.CurrentValue,
                p.MinThreshold,
                p.MaxThreshold,
                p.EnableAlarm,
                p.RegisterAddress,
                RegisterType = p.RegisterType.ToString(),
                DataType = p.DataType.ToString()
            })
        }));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var device = await _db.Devices
            .Include(d => d.Parameters)
            .FirstOrDefaultAsync(d => d.Id == id);

        if (device == null)
            return NotFound();

        return Ok(new
        {
            device.Id,
            device.Name,
            device.Code,
            device.Type,
            device.Location,
            Status = device.Status.ToString(),
            Protocol = device.Protocol.ToString(),
            device.IpAddress,
            device.Port,
            device.SlaveId,
            device.CreatedAt,
            device.LastUpdated,
            Parameters = device.Parameters.OrderBy(p =>
                            p.Name.Contains("班产") ? 1 :
                            p.Name.Contains("总产") ? 2 :
                            p.Name.Contains("更换电极") ? 3 :
                            p.Name.Contains("定位销") ? 4 :
                            p.Name.Contains("焊点") ? 5 :
                            p.Name.Contains("温度") ? 6 :
                            p.Name.Contains("湿度") ? 7 :
                            99
                        ).Select(p => new
            {
                p.Id,
                p.Name,
                p.Unit,
                p.CurrentValue,
                p.MinThreshold,
                p.MaxThreshold,
                p.EnableAlarm,
                p.RegisterAddress,
                RegisterType = p.RegisterType.ToString(),
                DataType = p.DataType.ToString()
            })
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateDeviceRequest request)
    {
        var device = new Device
        {
            Id = Guid.NewGuid(),
            Name = request.Name,
            Code = request.Code,
            Type = request.Type,
            Location = request.Location,
            Status = DeviceStatus.Offline,
            Protocol = request.Protocol,
            IpAddress = request.IpAddress,
            Port = request.Port,
            SlaveId = request.SlaveId,
            CreatedAt = DateTime.UtcNow,
            LastUpdated = DateTime.UtcNow
        };

        if (request.Parameters != null)
        {
            foreach (var p in request.Parameters)
            {
                device.Parameters.Add(new DeviceParameter
                {
                    Id = Guid.NewGuid(),
                    DeviceId = device.Id,
                    Name = p.Name,
                    Unit = p.Unit,
                    MinThreshold = p.MinThreshold,
                    MaxThreshold = p.MaxThreshold,
                    EnableAlarm = p.EnableAlarm,
                    RegisterAddress = p.RegisterAddress,
                    RegisterType = p.RegisterType,
                    DataType = p.DataType,
                    LastUpdated = DateTime.UtcNow
                });
            }
        }

        _db.Devices.Add(device);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = device.Id }, null);
    }

    [HttpPut("{id:guid}/status")]
    public async Task<IActionResult> UpdateStatus(Guid id, [FromBody] UpdateStatusRequest request)
    {
        var device = await _db.Devices.FindAsync(id);
        if (device == null)
            return NotFound();

        var oldStatus = device.Status;
        device.Status = request.Status;
        device.LastUpdated = DateTime.UtcNow;

        _db.DeviceStatusHistories.Add(new DeviceStatusHistory
        {
            Id = Guid.NewGuid(),
            DeviceId = device.Id,
            OldStatus = oldStatus,
            NewStatus = request.Status,
            Reason = request.Reason ?? "手动变更",
            Timestamp = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();
        return Ok(new { device.Id, Status = device.Status.ToString() });
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var device = await _db.Devices.FindAsync(id);
        if (device == null)
            return NotFound();

        _db.Devices.Remove(device);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}

public class CreateDeviceRequest
{
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public PlcProtocol Protocol { get; set; }
    public string IpAddress { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 502;
    public byte SlaveId { get; set; } = 1;
    public List<CreateParameterRequest>? Parameters { get; set; }
}

public class CreateParameterRequest
{
    public string Name { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public double MinThreshold { get; set; }
    public double MaxThreshold { get; set; }
    public bool EnableAlarm { get; set; }
    public string RegisterAddress { get; set; } = string.Empty;
    public ModbusRegisterType RegisterType { get; set; }
    public PlcDataType DataType { get; set; }
}

public class UpdateStatusRequest
{
    public DeviceStatus Status { get; set; }
    public string? Reason { get; set; }
}