namespace DigitalTwin.WinForms.Controls;

public partial class DesignCanvas : Panel
{
    private Control? _selectedControl;
    private bool _isDragging;
    private bool _isResizing;
    private Point _dragStartPoint;
    private Point _controlStartLocation;
    private Size _controlStartSize;
    private Point _lastMousePos;
    private ResizeDirection _resizeDirection;
    private const int HandleSize = 8;

    private enum ResizeDirection
    {
        None, N, S, E, W, NE, NW, SE, SW
    }

    public Control? SelectedControl => _selectedControl;

    public event EventHandler<Control?>? SelectionChanged;

    public DesignCanvas()
    {
        this.DoubleBuffered = true;
        this.BackColor = Color.FromArgb(40, 40, 40);
        this.AllowDrop = true;

        this.MouseDown += DesignCanvas_MouseDown;
        this.MouseMove += DesignCanvas_MouseMove;
        this.MouseUp += DesignCanvas_MouseUp;
        this.Paint += DesignCanvas_Paint;
        this.DragEnter += DesignCanvas_DragEnter;
        this.DragDrop += DesignCanvas_DragDrop;
    }

    public void AddControl(Control control)
    {
        control.MouseDown += ChildControl_MouseDown;
        control.MouseMove += ChildControl_MouseMove;
        control.MouseUp += ChildControl_MouseUp;
        this.Controls.Add(control);
        SelectControl(control);
    }

    private void SelectControl(Control? control)
    {
        _selectedControl = control;
        this.Invalidate();
        SelectionChanged?.Invoke(this, control);
    }

    private void DesignCanvas_DragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(typeof(string)) == true)
        {
            e.Effect = DragDropEffects.Copy;
        }
    }

    private void DesignCanvas_DragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(typeof(string)) is string controlType)
        {
            var clientPos = this.PointToClient(new Point(e.X, e.Y));
            Control? newControl = controlType switch
            {
                "Button" => new Button { Text = "button1", Size = new Size(100, 30) },
                "Label" => new Label { Text = "label1", AutoSize = false, Size = new Size(100, 23), TextAlign = ContentAlignment.MiddleLeft },
                "TextBox" => new TextBox { Text = "", Size = new Size(150, 23) },
                "CheckBox" => new CheckBox { Text = "checkBox1", Size = new Size(120, 24) },
                "ComboBox" => new ComboBox { Size = new Size(150, 23) },
                "PictureBox" => new PictureBox { Size = new Size(120, 100), BackColor = Color.FromArgb(60, 60, 60), BorderStyle = BorderStyle.FixedSingle },
                "Panel" => new Panel { Size = new Size(200, 150), BackColor = Color.FromArgb(55, 55, 58), BorderStyle = BorderStyle.FixedSingle },
                "DataGridView" => new DataGridView { Size = new Size(300, 200) },
                _ => null
            };

            if (newControl != null)
            {
                newControl.Location = new Point(
                    Math.Max(0, clientPos.X - newControl.Width / 2),
                    Math.Max(0, clientPos.Y - newControl.Height / 2)
                );
                AddControl(newControl);
            }
        }
    }

    private void DesignCanvas_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            SelectControl(null);
        }
    }

    private void DesignCanvas_MouseMove(object? sender, MouseEventArgs e)
    {
        if (_selectedControl != null)
        {
            var dir = GetResizeDirection(_selectedControl, e.Location);
            this.Cursor = dir switch
            {
                ResizeDirection.N or ResizeDirection.S => Cursors.SizeNS,
                ResizeDirection.E or ResizeDirection.W => Cursors.SizeWE,
                ResizeDirection.NE or ResizeDirection.SW => Cursors.SizeNESW,
                ResizeDirection.NW or ResizeDirection.SE => Cursors.SizeNWSE,
                _ => Cursors.Default
            };
        }
    }

    private void DesignCanvas_MouseUp(object? sender, MouseEventArgs e)
    {
        _isDragging = false;
        _isResizing = false;
    }

    private void ChildControl_MouseDown(object? sender, MouseEventArgs e)
    {
        if (sender is Control ctrl && e.Button == MouseButtons.Left)
        {
            SelectControl(ctrl);
            _lastMousePos = e.Location;

            var dir = GetResizeDirection(ctrl, e.Location);
            if (dir != ResizeDirection.None)
            {
                _isResizing = true;
                _resizeDirection = dir;
                _controlStartLocation = ctrl.Location;
                _controlStartSize = ctrl.Size;
                _dragStartPoint = ctrl.PointToScreen(e.Location);
            }
            else
            {
                _isDragging = true;
                _dragStartPoint = e.Location;
                _controlStartLocation = ctrl.Location;
            }

            ((Control)sender).Capture = true;
        }
    }

    private void ChildControl_MouseMove(object? sender, MouseEventArgs e)
    {
        if (sender is not Control ctrl) return;

        if (_isDragging)
        {
            var dx = e.X - _dragStartPoint.X;
            var dy = e.Y - _dragStartPoint.Y;
            ctrl.Location = new Point(
                _controlStartLocation.X + dx,
                _controlStartLocation.Y + dy
            );
        }
        else if (_isResizing)
        {
            var screenPos = ctrl.PointToScreen(e.Location);
            var dx = screenPos.X - _dragStartPoint.X;
            var dy = screenPos.Y - _dragStartPoint.Y;

            var newX = _controlStartLocation.X;
            var newY = _controlStartLocation.Y;
            var newW = _controlStartSize.Width;
            var newH = _controlStartSize.Height;

            switch (_resizeDirection)
            {
                case ResizeDirection.E: newW += dx; break;
                case ResizeDirection.S: newH += dy; break;
                case ResizeDirection.W: newX += dx; newW -= dx; break;
                case ResizeDirection.N: newY += dy; newH -= dy; break;
                case ResizeDirection.SE: newW += dx; newH += dy; break;
                case ResizeDirection.NE: newY += dy; newH -= dy; newW += dx; break;
                case ResizeDirection.SW: newX += dx; newW -= dx; newH += dy; break;
                case ResizeDirection.NW: newX += dx; newW -= dx; newY += dy; newH -= dy; break;
            }

            newW = Math.Max(20, newW);
            newH = Math.Max(20, newH);

            ctrl.Location = new Point(newX, newY);
            ctrl.Size = new Size(newW, newH);
        }
        else
        {
            var dir = GetResizeDirection(ctrl, e.Location);
            ctrl.Cursor = dir switch
            {
                ResizeDirection.N or ResizeDirection.S => Cursors.SizeNS,
                ResizeDirection.E or ResizeDirection.W => Cursors.SizeWE,
                ResizeDirection.NE or ResizeDirection.SW => Cursors.SizeNESW,
                ResizeDirection.NW or ResizeDirection.SE => Cursors.SizeNWSE,
                _ => Cursors.SizeAll
            };
        }
    }

    private void ChildControl_MouseUp(object? sender, MouseEventArgs e)
    {
        _isDragging = false;
        _isResizing = false;
        if (sender is Control ctrl)
        {
            ctrl.Capture = false;
        }
    }

    private ResizeDirection GetResizeDirection(Control ctrl, Point mousePos)
    {
        var r = new Rectangle(ctrl.Width - HandleSize, ctrl.Height - HandleSize, HandleSize, HandleSize);
        if (r.Contains(mousePos)) return ResizeDirection.SE;

        r = new Rectangle(0, ctrl.Height - HandleSize, HandleSize, HandleSize);
        if (r.Contains(mousePos)) return ResizeDirection.SW;

        r = new Rectangle(ctrl.Width - HandleSize, 0, HandleSize, HandleSize);
        if (r.Contains(mousePos)) return ResizeDirection.NE;

        r = new Rectangle(0, 0, HandleSize, HandleSize);
        if (r.Contains(mousePos)) return ResizeDirection.NW;

        if (mousePos.X >= ctrl.Width - HandleSize) return ResizeDirection.E;
        if (mousePos.X <= HandleSize) return ResizeDirection.W;
        if (mousePos.Y >= ctrl.Height - HandleSize) return ResizeDirection.S;
        if (mousePos.Y <= HandleSize) return ResizeDirection.N;

        return ResizeDirection.None;
    }

    private void DesignCanvas_Paint(object? sender, PaintEventArgs e)
    {
        if (_selectedControl != null && this.Controls.Contains(_selectedControl))
        {
            var g = e.Graphics;
            var rect = _selectedControl.Bounds;
            rect.Inflate(1, 1);

            using var pen = new Pen(Color.DodgerBlue, 1f)
            {
                DashStyle = System.Drawing.Drawing2D.DashStyle.Dash
            };
            g.DrawRectangle(pen, rect);

            var hc = HandleSize;
            var hb = new SolidBrush(Color.White);
            var hp = new Pen(Color.DodgerBlue, 1f);

            DrawHandle(g, hb, hp, rect.Left - hc / 2, rect.Top - hc / 2, hc);
            DrawHandle(g, hb, hp, rect.Right - hc / 2, rect.Top - hc / 2, hc);
            DrawHandle(g, hb, hp, rect.Left - hc / 2, rect.Bottom - hc / 2, hc);
            DrawHandle(g, hb, hp, rect.Right - hc / 2, rect.Bottom - hc / 2, hc);
            DrawHandle(g, hb, hp, rect.Left + rect.Width / 2 - hc / 2, rect.Top - hc / 2, hc);
            DrawHandle(g, hb, hp, rect.Left + rect.Width / 2 - hc / 2, rect.Bottom - hc / 2, hc);
            DrawHandle(g, hb, hp, rect.Left - hc / 2, rect.Top + rect.Height / 2 - hc / 2, hc);
            DrawHandle(g, hb, hp, rect.Right - hc / 2, rect.Top + rect.Height / 2 - hc / 2, hc);

            hb.Dispose();
            hp.Dispose();
        }
    }

    private void DrawHandle(Graphics g, Brush brush, Pen pen, int x, int y, int size)
    {
        g.FillRectangle(brush, x, y, size, size);
        g.DrawRectangle(pen, x, y, size, size);
    }
}