namespace DigitalTwin.Api.Models;

/// <summary>
/// 废气处理远程控制配置
/// 对应 appsettings.json 中的 ExhaustControl 节点
/// </summary>
public class ExhaustControlOptions
{
    /// <summary>是否启用远程控制（关闭后所有控制接口直接拒绝，页面按钮置灰）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>操作密码：一键启动、一键停止、故障复位均需先通过密码校验</summary>
    public string Password { get; set; } = "123456";

    /// <summary>密码校验通过后的免密有效期（分钟），有效期内重复操作无需再次输入</summary>
    public int TicketMinutes { get; set; } = 5;

    /// <summary>连续密码错误次数上限，达到后临时锁定</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>触发错误上限后的锁定时间（分钟）</summary>
    public int LockMinutes { get; set; } = 5;
}