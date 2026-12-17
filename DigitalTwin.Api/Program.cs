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
// 必须使用绝对路径：计划任务/服务启动时工作目录可能是 C:\Windows\System32，
// 相对路径会导致数据库被建到系统目录并无限膨胀，最终阻塞启动流程
var dbFilePath = Path.Combine(AppContext.BaseDirectory, "digitaltwin.db");
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite($"Data Source={dbFilePath}"));

// 注册单例服务（全局唯一实例）
builder.Services.AddSingleton<PlcCommunicationService>();  // PLC通信服务
builder.Services.AddSingleton<SerialPortService>();        // COM3串口数据服务
builder.Services.Configure<ExhaustTcpOptions>(
    builder.Configuration.GetSection("ExhaustTcp"));          // 废气处理独立TCP通道配置
builder.Services.AddSingleton<ExhaustTcpService>();        // 废气处理独立TCP数据服务
builder.Services.Configure<ExhaustControlOptions>(
    builder.Configuration.GetSection("ExhaustControl"));     // 废气处理远程控制（密码防护）配置
builder.Services.AddSingleton<ExhaustControlService>();   // 废气处理远程控制服务（密码校验+命令下发）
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
builder.Services.Configure<ExhaustArchiveOptions>(
    builder.Configuration.GetSection("ExhaustArchive"));      // 除尘数据归档配置
builder.Services.AddScoped<ExhaustEnergyService>();        // 除尘电能消耗统计服务（供页面柱状图）
builder.Services.AddHostedService<DataCollectionService>(); // 后台数据采集服务（定时轮询）
builder.Services.AddHostedService<ExhaustArchiveService>(); // 除尘数据归档服务（每5分钟写SQL Server）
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
    await SeedDataService.InitializeAsync(db, app.Configuration);  // 初始化种子数据（设备、参数定义等）
    
    // 加载OPC UA配置数据
    var opcUaConfigService = scope.ServiceProvider.GetRequiredService<OpcUaConfigService>();
    await opcUaConfigService.LoadConfigAsync();
    
    // 连接OPC UA服务器
    var opcUaService = scope.ServiceProvider.GetRequiredService<OpcUaService>();
    await opcUaService.ConnectAsync();
}

app.UseDefaultFiles();

// 构建时间戳注入：把首页里所有静态资源的 ?v= 版本参数替换为本次构建时间戳，
// 每次构建后 URL 自动变化，浏览器必然重新拉取 js/css，无需手工改版本号
app.Use(async (context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method) &&
        context.Request.Path.Equals("/index.html", StringComparison.OrdinalIgnoreCase))
    {
        var indexPath = Path.Combine(app.Environment.WebRootPath, "index.html");
        if (File.Exists(indexPath))
        {
            var html = await File.ReadAllTextAsync(indexPath);
            html = System.Text.RegularExpressions.Regex.Replace(html, "\\?v=[^\"]*", "?v=" + BuildVersion.Stamp);
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
            await context.Response.WriteAsync(html);
            return;
        }
    }
    await next();
});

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