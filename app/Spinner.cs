using Avalonia;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Threading;

namespace PsbbnManager;

/// <summary>
/// "Working on it". Turns a few times a second while it can be seen: an animation of the toolkit runs at
/// every frame of the screen, which on a 144 Hz one takes a whole processor core.
/// </summary>
class Spinner : Arc
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };

    public Spinner()
    {
        SweepAngle = 260;
        StrokeLineCap = PenLineCap.Round;
        timer.Tick += (_, _) => { if (IsEffectivelyVisible) StartAngle = (StartAngle + 17) % 360; };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); timer.Start(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); timer.Stop(); }
}
