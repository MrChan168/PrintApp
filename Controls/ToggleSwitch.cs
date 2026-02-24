using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrintApp.Controls
{
    /// <summary>
    /// 自定义滑动开关控件 (Toggle Switch)
    /// 原理：继承 CheckBox，重写 OnPaint 方法绘制成开关样式
    /// </summary>
    public class ToggleSwitch : CheckBox
    {
        public ToggleSwitch()
        {
            // 开启双缓冲和用户绘制模式，防止闪烁
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.Cursor = Cursors.Hand; // 鼠标移上去变成手型
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // 设置抗锯齿，使边缘平滑
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            // 清除背景 (使用父容器的背景色，实现透明效果)
            e.Graphics.Clear(this.Parent.BackColor);

            // --- 1. 绘制轨道 (圆角矩形) ---
            var trackRect = new Rectangle(0, 0, this.Width - 1, this.Height - 1);
            GraphicsPath path = new GraphicsPath();
            int radius = trackRect.Height; // 圆角半径等于高度，形成胶囊形状

            // 绘制左半圆和右半圆
            path.AddArc(trackRect.X, trackRect.Y, radius, radius, 90, 180);
            path.AddArc(trackRect.Right - radius, trackRect.Y, radius, radius, 270, 180);
            path.CloseFigure();

            // 选中时为绿色，未选中时为灰色
            Color trackColor = this.Checked ? Color.LimeGreen : Color.Gray;
            using (SolidBrush brush = new SolidBrush(trackColor))
            {
                e.Graphics.FillPath(brush, path);
            }

            // --- 2. 绘制滑块 (白色圆形) ---
            int padding = 3; // 滑块距离轨道的内边距
            int toggleSize = this.Height - padding * 2; // 滑块直径

            // 计算滑块X坐标：选中靠右，未选中靠左
            int toggleX = this.Checked ? (this.Width - toggleSize - padding) : padding;

            var toggleRect = new Rectangle(toggleX, padding, toggleSize, toggleSize);
            using (SolidBrush brush = new SolidBrush(Color.White))
            {
                e.Graphics.FillEllipse(brush, toggleRect);
            }
        }
    }
}
