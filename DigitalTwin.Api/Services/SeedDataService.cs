using DigitalTwin.Api.Data;
using DigitalTwin.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace DigitalTwin.Api.Services;

public class SeedDataService
{
    public static async Task InitializeAsync(AppDbContext db)
    {
        await CleanupLegacyDevicesAsync(db);
        await InitializeWeldingStationsAsync(db);
        await InitializeTemperatureHumiditySensorAsync(db);
    }

    private static async Task CleanupLegacyDevicesAsync(AppDbContext db)
    {
        var allDevices = await db.Devices.ToListAsync();
        var validTHCodes = new HashSet<string> { "TH-1", "TH-2", "TH-3", "TH-4", "TH-5", "TH-6", "TH-7", "TH-8", "TH-9", "TH-10", "TH-18", "TH-20", "TH-S-01" };
        var legacyDevices = allDevices
            .Where(d =>
            {
                if (d.Type == "温湿度传感器")
                    return d.Code != "TH-S-01";

                if (d.Type == "焊接工位")
                    return !validTHCodes.Contains(d.Code ?? "") || (d.Location ?? "").Contains("车间");

                return true;
            })
            .ToList();

        if (legacyDevices.Count > 0)
        {
            db.Devices.RemoveRange(legacyDevices);
            await db.SaveChangesAsync();
        }
    }

    private static async Task InitializeWeldingStationsAsync(AppDbContext db)
    {
        var existingCodes = await db.Devices
            .Where(d => d.Type == "焊接工位")
            .Select(d => d.Code)
            .ToListAsync();

        var devices = new[]
        {
            new
            {
                Name = "凸焊1单元",
                Code = "TH-1",
                Location = "凸焊线",
                SlaveId = (byte)1
            },
            new
            {
                Name = "凸焊2单元",
                Code = "TH-2",
                Location = "凸焊线",
                SlaveId = (byte)2
            },
            new
            {
                Name = "凸焊3单元",
                Code = "TH-3",
                Location = "凸焊线",
                SlaveId = (byte)3
            },
            new
            {
                Name = "凸焊4单元",
                Code = "TH-4",
                Location = "凸焊线",
                SlaveId = (byte)4
            },
            new
            {
                Name = "凸焊5单元",
                Code = "TH-5",
                Location = "凸焊线",
                SlaveId = (byte)5
            },
            new
            {
                Name = "凸焊6单元",
                Code = "TH-6",
                Location = "凸焊线",
                SlaveId = (byte)6
            },
            new
            {
                Name = "凸焊7单元",
                Code = "TH-7",
                Location = "凸焊线",
                SlaveId = (byte)7
            },
            new
            {
                Name = "凸焊8单元",
                Code = "TH-8",
                Location = "凸焊线",
                SlaveId = (byte)8
            },
            new
            {
                Name = "凸焊9单元",
                Code = "TH-9",
                Location = "凸焊线",
                SlaveId = (byte)9
            },
            new
            {
                Name = "凸焊10单元",
                Code = "TH-10",
                Location = "凸焊线",
                SlaveId = (byte)10
            },
            new
            {
                Name = "凸焊18单元",
                Code = "TH-18",
                Location = "凸焊线",
                SlaveId = (byte)18
            },
            new
            {
                Name = "凸焊20单元",
                Code = "TH-20",
                Location = "凸焊线",
                SlaveId = (byte)20
            }
        };

        foreach (var item in devices)
        {
            if (existingCodes.Contains(item.Code))
                continue;

            var device = new Device
            {
                Id = Guid.NewGuid(),
                Name = item.Name,
                Code = item.Code,
                Type = "焊接工位",
                Location = item.Location,
                Status = DeviceStatus.Running,
                Protocol = PlcProtocol.ModbusRtu,
                IpAddress = "",
                Port = 0,
                SlaveId = item.SlaveId,
                SerialPort = "COM3",
                BaudRate = 9600,
                DataBits = 8,
                StopBits = StopBitsType.One,
                Parity = ParityType.None,
                CreatedAt = DateTime.UtcNow,
                LastUpdated = DateTime.UtcNow
            };

            device.Parameters.Add(new DeviceParameter
            {
                Id = Guid.NewGuid(),
                DeviceId = device.Id,
                Name = $"站点{item.SlaveId}_班产计数",
                Unit = "件",
                MinThreshold = 0,
                MaxThreshold = 1000,
                EnableAlarm = false,
                RegisterAddress = "",
                RegisterType = ModbusRegisterType.HoldingRegister,
                DataType = PlcDataType.UInt16,
                LastUpdated = DateTime.UtcNow
            });

            device.Parameters.Add(new DeviceParameter
            {
                Id = Guid.NewGuid(),
                DeviceId = device.Id,
                Name = $"站点{item.SlaveId}_总产计数",
                Unit = "件",
                MinThreshold = 0,
                MaxThreshold = 99999,
                EnableAlarm = false,
                RegisterAddress = "",
                RegisterType = ModbusRegisterType.HoldingRegister,
                DataType = PlcDataType.UInt16,
                LastUpdated = DateTime.UtcNow
            });

            device.Parameters.Add(new DeviceParameter
            {
                Id = Guid.NewGuid(),
                DeviceId = device.Id,
                Name = $"站点{item.SlaveId}_更换电极计数",
                Unit = "次",
                MinThreshold = 0,
                MaxThreshold = 500,
                EnableAlarm = true,
                RegisterAddress = "",
                RegisterType = ModbusRegisterType.HoldingRegister,
                DataType = PlcDataType.UInt16,
                LastUpdated = DateTime.UtcNow
            });

            device.Parameters.Add(new DeviceParameter
            {
                Id = Guid.NewGuid(),
                DeviceId = device.Id,
                Name = $"站点{item.SlaveId}_定位销计数",
                Unit = "次",
                MinThreshold = 0,
                MaxThreshold = 10000,
                EnableAlarm = false,
                RegisterAddress = "",
                RegisterType = ModbusRegisterType.HoldingRegister,
                DataType = PlcDataType.UInt16,
                LastUpdated = DateTime.UtcNow
            });

            device.Parameters.Add(new DeviceParameter
            {
                Id = Guid.NewGuid(),
                DeviceId = device.Id,
                Name = $"站点{item.SlaveId}_焊点计数",
                Unit = "点",
                MinThreshold = 0,
                MaxThreshold = 99999,
                EnableAlarm = false,
                RegisterAddress = "",
                RegisterType = ModbusRegisterType.HoldingRegister,
                DataType = PlcDataType.UInt16,
                LastUpdated = DateTime.UtcNow
            });

            db.Devices.Add(device);
        }

        await db.SaveChangesAsync();
    }

    private static async Task InitializeTemperatureHumiditySensorAsync(AppDbContext db)
    {
        var existing = await db.Devices
            .FirstOrDefaultAsync(d => d.Code == "THS-F1");

        if (existing != null)
            return;

        var device = new Device
        {
            Id = Guid.NewGuid(),
            Name = "温湿度传感器 F1",
            Code = "THS-F1",
            Type = "温湿度传感器",
            Location = "车间环境",
            Status = DeviceStatus.Running,
            Protocol = PlcProtocol.ModbusRtu,
            IpAddress = "",
            Port = 0,
            SlaveId = 1,
            SerialPort = "COM3",
            BaudRate = 9600,
            DataBits = 8,
            StopBits = StopBitsType.One,
            Parity = ParityType.None,
            CreatedAt = DateTime.UtcNow,
            LastUpdated = DateTime.UtcNow
        };

        device.Parameters.Add(new DeviceParameter
        {
            Id = Guid.NewGuid(),
            DeviceId = device.Id,
            Name = "站点1_温度",
            Unit = "°C",
            MinThreshold = -10,
            MaxThreshold = 50,
            EnableAlarm = true,
            RegisterAddress = "",
            RegisterType = ModbusRegisterType.HoldingRegister,
            DataType = PlcDataType.Float32,
            LastUpdated = DateTime.UtcNow
        });

        device.Parameters.Add(new DeviceParameter
        {
            Id = Guid.NewGuid(),
            DeviceId = device.Id,
            Name = "站点1_湿度",
            Unit = "%RH",
            MinThreshold = 20,
            MaxThreshold = 80,
            EnableAlarm = true,
            RegisterAddress = "",
            RegisterType = ModbusRegisterType.HoldingRegister,
            DataType = PlcDataType.Float32,
            LastUpdated = DateTime.UtcNow
        });

        db.Devices.Add(device);
        await db.SaveChangesAsync();
    }
}