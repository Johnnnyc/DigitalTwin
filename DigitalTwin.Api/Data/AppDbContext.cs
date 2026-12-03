using DigitalTwin.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace DigitalTwin.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Device> Devices => Set<Device>();
    public DbSet<DeviceParameter> DeviceParameters => Set<DeviceParameter>();
    public DbSet<ParameterDataPoint> ParameterDataPoints => Set<ParameterDataPoint>();
    public DbSet<DeviceStatusHistory> DeviceStatusHistories => Set<DeviceStatusHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DeviceParameter>()
            .HasOne(p => p.Device)
            .WithMany(d => d.Parameters)
            .HasForeignKey(p => p.DeviceId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ParameterDataPoint>()
            .HasOne(d => d.Parameter)
            .WithMany(p => p.DataPoints)
            .HasForeignKey(d => d.ParameterId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<DeviceStatusHistory>()
            .HasOne<Device>()
            .WithMany(d => d.History)
            .HasForeignKey(h => h.DeviceId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Device>()
            .HasIndex(d => d.Code)
            .IsUnique();
    }
}