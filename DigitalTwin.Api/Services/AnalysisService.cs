using DigitalTwin.Api.Data;
using DigitalTwin.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace DigitalTwin.Api.Services;

public class AnalysisService
{
    private readonly AppDbContext _db;

    public AnalysisService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<object> GetDashboardSummary()
    {
        var devices = await _db.Devices.Include(d => d.Parameters).ToListAsync();

        return new
        {
            TotalDevices = devices.Count,
            OnlineDevices = devices.Count(d => d.Status == DeviceStatus.Running),
            IdleDevices = devices.Count(d => d.Status == DeviceStatus.Idle),
            FaultDevices = devices.Count(d => d.Status == DeviceStatus.Fault),
            OfflineDevices = devices.Count(d => d.Status == DeviceStatus.Offline),
            MaintenanceDevices = devices.Count(d => d.Status == DeviceStatus.Maintenance),
            Devices = devices.Select(d => new
            {
                d.Id,
                d.Name,
                d.Code,
                d.Type,
                d.Location,
                Status = d.Status.ToString(),
                d.LastUpdated,
                Parameters = d.Parameters.Select(p => new
                {
                    p.Id,
                    p.Name,
                    p.Unit,
                    p.CurrentValue,
                    p.MinThreshold,
                    p.MaxThreshold,
                    p.EnableAlarm,
                    IsAlarm = p.EnableAlarm &&
                        (p.CurrentValue < p.MinThreshold || p.CurrentValue > p.MaxThreshold)
                })
            })
        };
    }

    public async Task<object> GetDeviceTrend(Guid deviceId, string parameterName, int hours = 24)
    {
        var parameter = await _db.DeviceParameters
            .FirstOrDefaultAsync(p => p.DeviceId == deviceId && p.Name == parameterName);

        if (parameter == null)
            return new { error = "参数不存在" };

        var since = DateTime.UtcNow.AddHours(-hours);
        var dataPoints = await _db.ParameterDataPoints
            .Where(d => d.ParameterId == parameter.Id && d.Timestamp >= since)
            .OrderBy(d => d.Timestamp)
            .Select(d => new
            {
                d.Timestamp,
                d.Value,
                d.IsAlarm
            })
            .ToListAsync();

        return new
        {
            ParameterName = parameter.Name,
            Unit = parameter.Unit,
            MinThreshold = parameter.MinThreshold,
            MaxThreshold = parameter.MaxThreshold,
            DataPoints = dataPoints
        };
    }

    public async Task<object> GetAlarmHistory(int hours = 24)
    {
        var since = DateTime.UtcNow.AddHours(-hours);
        var alarms = await _db.ParameterDataPoints
            .Where(d => d.IsAlarm && d.Timestamp >= since)
            .Include(d => d.Parameter)
            .ThenInclude(p => p.Device)
            .OrderByDescending(d => d.Timestamp)
            .Select(d => new
            {
                d.Id,
                d.Timestamp,
                d.Value,
                ParameterName = d.Parameter.Name,
                Unit = d.Parameter.Unit,
                MinThreshold = d.Parameter.MinThreshold,
                MaxThreshold = d.Parameter.MaxThreshold,
                DeviceName = d.Parameter.Device.Name,
                DeviceCode = d.Parameter.Device.Code
            })
            .Take(200)
            .ToListAsync();

        return alarms;
    }
}