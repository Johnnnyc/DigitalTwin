namespace DigitalTwin.WinForms.Controls;

public partial class ToolboxPanel : Panel
{
    private readonly ListBox _listBox;

    private static readonly (string Name, string Display)[] ControlTypes =
    {
        ("Button", "Button 按钮"),
        ("Label", "Label 标签"),
        ("TextBox", "TextBox 文本框"),
        ("CheckBox", "CheckBox 复选框"),
        ("ComboBox", "ComboBox 下拉框"),
        ("PictureBox", "PictureBox 图片框"),
        ("Panel", "Panel 面板"),
        ("DataGridView", "DataGridView 表格"),
    };

    public ToolboxPanel()
    {
        this.DoubleBuffered = true;
        this.BackColor = Color.FromArgb(45, 45, 48);
        this.Width = 180;

        var titleLabel = new Label
        {
            Text = "工具箱",
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei", 10F, FontStyle.Bold),
            Location = new Point(8, 8),
            AutoSize = true
        };

        _listBox = new ListBox
        {
            Location = new Point(4, 34),
            Size = new Size(this.Width - 8, this.Height - 42),
            BackColor = Color.FromArgb(37, 37, 38),
            ForeColor = Color.FromArgb(220, 220, 220),
            BorderStyle = BorderStyle.None,
            Font = new Font("Microsoft YaHei", 9F),
            IntegralHeight = false,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };

        foreach (var (name, display) in ControlTypes)
        {
            _listBox.Items.Add(new ToolboxItem(name, display));
        }

        _listBox.MouseDown += ListBox_MouseDown;
        _listBox.DrawMode = DrawMode.OwnerDrawFixed;
        _listBox.ItemHeight = 32;
        _listBox.DrawItem += ListBox_DrawItem;

        this.Controls.Add(titleLabel);
        this.Controls.Add(_listBox);
    }

    private void ListBox_MouseDown(object? sender, MouseEventArgs e)
    {
        var index = _listBox.IndexFromPoint(e.Location);
        if (index >= 0 && _listBox.Items[index] is ToolboxItem item)
        {
            _listBox.SelectedIndex = index;
            this.DoDragDrop(item.ControlType, DragDropEffects.Copy);
        }
    }

    private void ListBox_DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;

        e.DrawBackground();
        var item = (ToolboxItem)_listBox.Items[e.Index];

        var isSelected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;

        using var bgBrush = new SolidBrush(isSelected
            ? Color.FromArgb(0, 122, 204)
            : Color.FromArgb(37, 37, 38));
        e.Graphics.FillRectangle(bgBrush, e.Bounds);

        var iconRect = new Rectangle(e.Bounds.X + 6, e.Bounds.Y + 6, 20, 20);
        using var iconBrush = new SolidBrush(Color.FromArgb(100, 100, 100));
        e.Graphics.FillRectangle(iconBrush, iconRect);

        using var iconPen = new Pen(Color.FromArgb(150, 150, 150));
        e.Graphics.DrawRectangle(iconPen, iconRect);

        var textRect = new Rectangle(e.Bounds.X + 34, e.Bounds.Y, e.Bounds.Width - 40, e.Bounds.Height);
        using var textBrush = new SolidBrush(isSelected ? Color.White : Color.FromArgb(220, 220, 220));
        var sf = new StringFormat { LineAlignment = StringAlignment.Center };
        e.Graphics.DrawString(item.DisplayName, e.Font!, textBrush, textRect, sf);
    }

    private record ToolboxItem(string ControlType, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }
}