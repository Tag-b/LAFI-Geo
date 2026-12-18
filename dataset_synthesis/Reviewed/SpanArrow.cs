using System.Drawing;
using System.Drawing.Drawing2D;
namespace HilbertReviewedV11;
public sealed partial class Drawing
{
    public void SpanArrow(PointF a,PointF b)
    {
        using var pen=new Pen(Color.FromArgb(45,45,45),1.3f);
        using var cap=new AdjustableArrowCap(3.2f,4,true);pen.CustomStartCap=cap;pen.CustomEndCap=cap;g.DrawLine(pen,a,b);
    }
}
