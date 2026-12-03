// ============================================================
// 数字孪生上位机 - 主程序入口
// 功能：配置依赖注入、初始化数据库、启动数据采集服务
// ============================================================

using DigitalTwin.Api.Data;
using DigitalTwin.Api.Hubs;
using DigitalTwin.Api.Models;
using DigitalTwin.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// 显式配置Web服务器监听端口，避免端口冲突
builder.WebHost.UseUrls("http://0.0.0.0:5155");

// 配置后台服务异常策略：单个服务异常不终止整个主机
builder.Services.Configure<HostOptions>(options =>
{
    options.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;
});

// 注册控制器和SignalR实时通信服务
builder.Services.AddControllers();
builder.Services.AddSignalR();

// 配置SQLite数据库连接
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite("Data Source=digitaltwin.db"));

// 注册单例服务（全局唯一实例）
builder.Services.AddSingleton<PlcCommunicationService>();  // PLC通信服务
builder.Services.AddSingleton<SerialPortService>();        // COM3串口数据服务
builder.Services.AddSingleton<TablestoreService>();        // 阿里云Tablestore数据存储服务
builder.Services.AddSingleton<OpcUaConfigService>(sp =>    // OPC UA配置服务
    new OpcUaConfigService(
        sp.GetRequiredService<ILogger<OpcUaConfigService>>(),
        Path.Combine(AppContext.BaseDirectory, "config.xlsx")));
builder.Services.AddSingleton<OpcUaService>();             // OPC UA通信服务
builder.Services.AddScoped<AnalysisService>();             // 数据分析服务（每次请求新建实例）
builder.Services.AddSingleton<DingTalkService>();         // 钉钉机器人消息推送服务
builder.Services.Configure<SensorMaskNotificationOptions>(
    builder.Configuration.GetSection("SensorMaskNotification")); // 传感器屏蔽通知配置
builder.Services.AddHostedService<DataCollectionService>(); // 后台数据采集服务（定时轮询）
builder.Services.AddHostedService<SensorMaskNotificationService>(); // 传感器屏蔽定时通知服务（早8点/晚8点）

// 配置CORS跨域策略，允许前端任意访问
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials()
              .SetIsOriginAllowed(_ => true);
    });
});

var app = builder.Build();

// 应用启动时初始化数据库和测试数据
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();  // 确保数据库表已创建
    await SeedDataService.InitializeAsync(db);  // 初始化种子数据（设备、参数定义等）
    
    // 加载OPC UA配置数据
    var opcUaConfigService = scope.ServiceProvider.GetRequiredService<OpcUaConfigService>();
    await opcUaConfigService.LoadConfigAsync();
    
    // 连接OPC UA服务器
    var opcUaService = scope.ServiceProvider.GetRequiredService<OpcUaService>();
    await opcUaService.ConnectAsync();
}

app.UseDefaultFiles();

// 配置静态文件服务，添加 3D 模型文件 (.glb, .gltf) 的 MIME 类型支持
// ASP.NET Core 默认不识别这些扩展名，会返回 404
var provider = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
provider.Mappings[".glb"] = "model/gltf-binary";
provider.Mappings[".gltf"] = "model/gltf+json";
provider.Mappings[".obj"] = "application/obj";
provider.Mappings[".fbx"] = "application/octet-stream";
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = provider
});

app.UseCors();
app.MapControllers();
app.MapHub<DigitalTwinHub>("/hub/digitaltwin");

app.Run();