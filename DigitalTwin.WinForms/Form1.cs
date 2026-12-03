using DigitalTwin.WinForms.Controls;

namespace DigitalTwin.WinForms;

public partial class Form1 : Form
{
    private ToolboxPanel _toolbox;
    private DesignCanvas _canvas;
    private PropertyGrid _propertyGrid;
    private SplitContainer _mainSplitter;
    private SplitContainer _rightSplitter;

    public Form1()
    {
        InitializeComponent();
        SetupDesigner();
    }

    private void SetupDesigner()
    {
        this.DoubleBuffered = true;

        _toolbox = new ToolboxPanel { Dock = DockStyle.Fill };

        _canvas = new DesignCanvas { Dock = DockStyle.Fill };
        _canvas.SelectionChanged += Canvas_SelectionChanged;

        _propertyGrid = new PropertyGrid
        {
            Dock = DockStyle.Fill,
            ToolbarVisible = false,
            HelpVisible = false,
            BackColor = Color.FromArgb(45, 45, 48),
            ForeColor = Color.FromArgb(220, 220, 220),
            ViewBackColor = Color.FromArgb(37, 37, 38),
            ViewForeColor = Color.FromArgb(220, 220, 220),
            LineColor = Color.FromArgb(60, 60, 63),
            CategoryForeColor = Color.FromArgb(220, 220, 220)
        };

        _rightSplitter = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterDistance = 240,
            Panel1MinSize = 100,
            Panel2MinSize = 100
        };
        _rightSplitter.Panel2.Controls.Add(_propertyGrid);

        _mainSplitter = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterDistance = 180,
            Panel1MinSize = 120,
            Panel2MinSize = 300
        };
        _mainSplitter.Panel1.Controls.Add(_toolbox);
        _mainSplitter.Panel2.Controls.Add(_rightSplitter);
        _rightSplitter.Panel1.Controls.Add(_canvas);

        this.Controls.Add(_mainSplitter);
    }

    private void Canvas_SelectionChanged(object? sender, Control? selectedControl)
    {
        _propertyGrid.SelectedObject = selectedControl;
    }
}