using System.Drawing;

namespace HilbertAligned;

public sealed partial class Renderer
{
    private static double BoxGap(PointF p,RectangleF box)
    {
        double x=Math.Clamp(p.X,box.Left,box.Right),y=Math.Clamp(p.Y,box.Top,box.Bottom);
        return Math.Sqrt(Math.Pow(p.X-x,2)+Math.Pow(p.Y-y,2));
    }
    private bool FreeDimension(RectangleF box)
    {
        if(box.Left<12||box.Top<12||box.Right>width-12||box.Bottom>height-12)return false;
        var padded=box;padded.Inflate(7,7);
        return !occupied.Concat(blocked).Any(r=>r.IntersectsWith(padded))&&!segments.Any(s=>SegmentHits(padded,s.A,s.B));
    }
    private void PutDimension(string value,PointF a,PointF b)
    {
        var size=g.MeasureString(value,numberFont,new PointF(),StringFormat.GenericTypographic);size.Width+=3;size.Height+=2;
        double dx=b.X-a.X,dy=b.Y-a.Y,length=Math.Sqrt(dx*dx+dy*dy);RectangleF best=new();double score=double.PositiveInfinity;
        if(length<1)
        {
            for(int radius=16;radius<=80;radius+=4)for(int i=0;i<32;i++)
            {
                double theta=i*Math.PI/16;var box=new RectangleF((float)(a.X+Math.Cos(theta)*radius-size.Width/2),(float)(a.Y+Math.Sin(theta)*radius-size.Height/2),size.Width,size.Height);
                if(!FreeDimension(box))continue;double candidate=BoxGap(a,box)+radius*.1+i*.0001;
                if(candidate<score){score=candidate;best=box;}
            }
        }
        else
        {
            double nx=-dy/length,ny=dx/length,support=(Math.Abs(nx)*size.Width+Math.Abs(ny)*size.Height)/2;
            foreach(double t in new[]{.5,.6,.4,.7,.3,.8,.2,.85,.15})foreach(int side in new[]{1,-1})foreach(double gap in new[]{4.0,7.0,10.0,14.0})
            {
                var center=new PointF((float)(a.X+t*dx+side*nx*(support+gap)),(float)(a.Y+t*dy+side*ny*(support+gap)));
                var box=new RectangleF(center.X-size.Width/2,center.Y-size.Height/2,size.Width,size.Height);
                if(!FreeDimension(box))continue;
                double candidate=gap+Math.Abs(t-.5)*20+(side<0?.01:0);
                if(candidate<score){score=candidate;best=box;}
            }
        }
        if(double.IsPositiveInfinity(score))throw new InvalidDataException("Sparse dimension cannot fit; resample geometry/view");
        occupied.Add(best);Placements.Add(new("dimension",value,best.X,best.Y,best.Width,best.Height));
    }
}
