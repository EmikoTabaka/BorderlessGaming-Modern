// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using BorderlessGaming.Services;

namespace BorderlessGaming.Forms
{
    public sealed class ScreenRegionSelectorForm : Form
    {
        private enum DragMode
        {
            None = 0,
            Drawing = 1,
            Moving = 2
        }

        private const int WM_DPICHANGED = 0x02E0;

        private readonly string _language;
        private Rectangle _selection;
        private Point _dragAnchor;
        private Point _moveOffset;
        private DragMode _mode = DragMode.None;
        private bool _hasSelection;

        public ScreenRegionSelectorForm(string language = "pl")
        {
            _language = language;
            AutoScaleMode = AutoScaleMode.None;

            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer,
                true);
            DoubleBuffered = true;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Rectangle virtualScreen = SystemInformation.VirtualScreen;
            Bounds = virtualScreen.IsEmpty ? (Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080)) : virtualScreen;

            BackColor = Color.FromArgb(12, 12, 16);
            Opacity = 0.48;
            TopMost = true;
            ShowInTaskbar = false;
            KeyPreview = true;
            Cursor = Cursors.Cross;
            Text = NativeStrings.AreaSelectorWindowTitle(language);
        }

        public Point CurrentTopLeft { get; private set; }

        public Point CurrentBottomRight { get; private set; }

        public static Rectangle NormalizeSelection(Point anchor, Point current)
        {
            int x = Math.Min(anchor.X, current.X);
            int y = Math.Min(anchor.Y, current.Y);
            int width = Math.Abs(current.X - anchor.X);
            int height = Math.Abs(current.Y - anchor.Y);
            return new Rectangle(x, y, width, height);
        }

        public static (Point TopLeft, Point BottomRight) ToVirtualScreenBounds(
            Rectangle clientSelection,
            Rectangle virtualScreenBounds)
        {
            var topLeft = new Point(
                virtualScreenBounds.Left + clientSelection.Left,
                virtualScreenBounds.Top + clientSelection.Top);
            var bottomRight = new Point(
                virtualScreenBounds.Left + clientSelection.Right,
                virtualScreenBounds.Top + clientSelection.Bottom);
            return (topLeft, bottomRight);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button == MouseButtons.Right)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            if (_hasSelection && _selection.Contains(e.Location))
            {
                _mode = DragMode.Moving;
                _moveOffset = new Point(e.X - _selection.X, e.Y - _selection.Y);
                Capture = true;
                Cursor = Cursors.SizeAll;
                return;
            }

            _mode = DragMode.Drawing;
            _dragAnchor = e.Location;
            _selection = new Rectangle(e.Location, Size.Empty);
            _hasSelection = true;
            Capture = true;
            Cursor = Cursors.Cross;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_mode == DragMode.Drawing)
            {
                _selection = NormalizeSelection(_dragAnchor, e.Location);
                Invalidate();
                return;
            }

            if (_mode == DragMode.Moving)
            {
                int maxX = Math.Max(0, ClientSize.Width - _selection.Width);
                int maxY = Math.Max(0, ClientSize.Height - _selection.Height);
                int nextX = Math.Clamp(e.X - _moveOffset.X, 0, maxX);
                int nextY = Math.Clamp(e.Y - _moveOffset.Y, 0, maxY);
                _selection.Location = new Point(nextX, nextY);
                Invalidate();
                return;
            }

            Cursor = (_hasSelection && _selection.Contains(e.Location))
                ? Cursors.SizeAll
                : Cursors.Cross;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (e.Button != MouseButtons.Left || _mode == DragMode.None)
            {
                return;
            }

            _mode = DragMode.None;
            Capture = false;

            if (_selection.Width < 4 || _selection.Height < 4)
            {
                _hasSelection = false;
                _selection = Rectangle.Empty;
                Cursor = Cursors.Cross;
            }
            else
            {
                Cursor = _selection.Contains(e.Location) ? Cursors.SizeAll : Cursors.Cross;
            }

            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (_mode != DragMode.None && !Capture)
            {
                _mode = DragMode.None;
                if (_selection.Width < 4 || _selection.Height < 4)
                {
                    _hasSelection = false;
                    _selection = Rectangle.Empty;
                }
                Cursor = Cursors.Cross;
                Invalidate();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);

            if (e.Button == MouseButtons.Left &&
                _hasSelection &&
                _selection.Width >= 4 &&
                _selection.Height >= 4 &&
                _selection.Contains(e.Location))
            {
                ConfirmSelection();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            if (e.KeyCode == Keys.Enter &&
                _hasSelection &&
                _selection.Width >= 4 &&
                _selection.Height >= 4)
            {
                ConfirmSelection();
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DPICHANGED)
            {
                m.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            DrawInstructionBanner(g);

            if (_hasSelection && _selection.Width > 0 && _selection.Height > 0)
            {
                DrawSelectionOverlay(g);
            }
        }

        private void ConfirmSelection()
        {
            (Point topLeft, Point bottomRight) = ToVirtualScreenBounds(_selection, Bounds);
            CurrentTopLeft = topLeft;
            CurrentBottomRight = bottomRight;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void DrawInstructionBanner(Graphics g)
        {
            string instruction = NativeStrings.AreaSelectorInstruction(_language);
            using var font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point);
            Size textSize = TextRenderer.MeasureText(instruction, font);

            Rectangle primary = Screen.PrimaryScreen?.Bounds ?? Bounds;
            int bannerW = Math.Min(ClientSize.Width - 32, textSize.Width + 28);
            int bannerH = textSize.Height + 14;
            int primaryCenterClientX = (primary.Left - Bounds.Left) + (primary.Width / 2);
            int bannerX = Math.Clamp(primaryCenterClientX - (bannerW / 2), 16, Math.Max(16, ClientSize.Width - bannerW - 16));
            int bannerY = Math.Clamp((primary.Top - Bounds.Top) + 20, 12, Math.Max(12, ClientSize.Height - bannerH - 12));
            var bannerRect = new Rectangle(bannerX, bannerY, bannerW, bannerH);

            using var bgBrush = new SolidBrush(Color.FromArgb(230, 20, 16, 18));
            using var borderPen = new Pen(Color.FromArgb(220, 154, 27, 26), 1.5f);
            g.FillRectangle(bgBrush, bannerRect);
            g.DrawRectangle(borderPen, bannerRect);

            TextRenderer.DrawText(
                g,
                instruction,
                font,
                bannerRect,
                Color.FromArgb(245, 244, 240, 240),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private void DrawSelectionOverlay(Graphics g)
        {
            using var fillBrush = new SolidBrush(Color.FromArgb(105, 96, 2, 1));
            using var outerPen = new Pen(Color.FromArgb(230, 239, 231, 231), 1f);
            using var innerPen = new Pen(Color.FromArgb(255, 154, 27, 26), 2f);

            g.FillRectangle(fillBrush, _selection);
            g.DrawRectangle(outerPen, Rectangle.Inflate(_selection, 1, 1));
            g.DrawRectangle(innerPen, _selection);

            const int handleSize = 8;
            const int half = handleSize / 2;
            var corners = new[]
            {
                new Rectangle(_selection.Left - half, _selection.Top - half, handleSize, handleSize),
                new Rectangle(_selection.Right - half, _selection.Top - half, handleSize, handleSize),
                new Rectangle(_selection.Left - half, _selection.Bottom - half, handleSize, handleSize),
                new Rectangle(_selection.Right - half, _selection.Bottom - half, handleSize, handleSize)
            };

            using var handleBrush = new SolidBrush(Color.FromArgb(245, 239, 231, 231));
            using var handlePen = new Pen(Color.FromArgb(255, 96, 2, 1), 1.5f);
            foreach (Rectangle corner in corners)
            {
                g.FillRectangle(handleBrush, corner);
                g.DrawRectangle(handlePen, corner);
            }

            (Point topLeft, _) = ToVirtualScreenBounds(_selection, Bounds);
            string label = $"{_selection.Width} × {_selection.Height}  ({topLeft.X}, {topLeft.Y})";
            using var labelFont = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
            Size labelSize = TextRenderer.MeasureText(label, labelFont);
            int pillW = labelSize.Width + 16;
            int pillH = labelSize.Height + 8;
            int pillX = Math.Clamp(_selection.Left, 8, Math.Max(8, ClientSize.Width - pillW - 8));
            int pillY = _selection.Top >= pillH + 14
                ? _selection.Top - pillH - 6
                : Math.Min(ClientSize.Height - pillH - 8, _selection.Bottom + 6);

            var pillRect = new Rectangle(pillX, pillY, pillW, pillH);
            using var pillBrush = new SolidBrush(Color.FromArgb(235, 20, 16, 18));
            g.FillRectangle(pillBrush, pillRect);
            g.DrawRectangle(innerPen, pillRect);

            TextRenderer.DrawText(
                g,
                label,
                labelFont,
                pillRect,
                Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
