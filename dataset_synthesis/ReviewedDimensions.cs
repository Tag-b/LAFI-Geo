using System.Drawing;

namespace HilbertAligned;

public record DimensionBinding(string Attribute,string PrintedValue,float FromX,float FromY,float ToX,float ToY,float X,float Y,float Width,float Height,double TargetDistance,double CompetitorDistance);

public sealed partial class Renderer
{
    public List<DimensionBinding> DimensionBindings {get;}=[];
    private static double PointSegmentGap(PointF p,PointF a,PointF b)
    {
        double ux=b.X-a.X,uy=b.Y-a.Y,n=ux*ux+uy*uy;
        double t=n<1e-8?0:Math.Clamp(((p.X-a.X)*ux+(p.Y-a.Y)*uy)/n,0,1);
        return Math.Sqrt(Math.Pow(p.X-a.X-t*ux,2)+Math.Pow(p.Y-a.Y-t*uy,2));
    }
    private static bool SameSupport(PointF a,PointF b,PointF c,PointF d)
    {
        double ux=b.X-a.X,uy=b.Y-a.Y,len=Math.Sqrt(ux*ux+uy*uy);
        if(len<1)return false;
        return Math.Abs(ux*(c.Y-a.Y)-uy*(c.X-a.X))/len<2.5&&Math.Abs(ux*(d.Y-a.Y)-uy*(d.X-a.X))/len<2.5;
    }
    private void PutReviewedDimension(string attribute,string value,PointF a,PointF b)
    {
        var size=g.MeasureString(value,numberFont,new PointF(),StringFormat.GenericTypographic);size.Width+=3;size.Height+=2;
        double ux=b.X-a.X,uy=b.Y-a.Y,len=Math.Sqrt(ux*ux+uy*uy),bestScore=double.PositiveInfinity;
        RectangleF best=new();double bestTarget=0,bestOther=0;
        var competitors=segments.Where(s=>Distance(s.A,s.B)>18&&!SameSupport(a,b,s.A,s.B)).ToArray();
        void Consider(PointF center,double preference)
        {
            var box=new RectangleF(center.X-size.Width/2,center.Y-size.Height/2,size.Width,size.Height);
            if(!FreeDimension(box))return;
            double own=PointSegmentGap(center,a,b);
            double other=competitors.Length==0?10000:competitors.Min(s=>PointSegmentGap(center,s.A,s.B));
            // Numeric labels must be closest to their own stroke, not merely
            // in an empty rectangle. Arc-angle labels are anchored to a point.
            double margin=len<1?0:other-own;
            if(len>=1&&margin<7)return;
            var anchors=ProtectedRegions.Where(p=>p.Kind=="point_anchor").ToArray();
            bool outside=anchors.Length>0&&(center.X<anchors.Min(p=>p.X)||center.X>anchors.Max(p=>p.X+p.Width));
            double score=own+preference+Math.Max(0,20-margin)*1.7-(outside?6:0);
            if(score<bestScore){bestScore=score;best=box;bestTarget=own;bestOther=other;}
        }
        if(len<1)
        {
            for(int radius=18;radius<=66;radius+=4)for(int i=0;i<32;i++)
                Consider(new((float)(a.X+Math.Cos(i*Math.PI/16)*radius),(float)(a.Y+Math.Sin(i*Math.PI/16)*radius)),radius*.2);
        }
        else
        {
            double nx=-uy/len,ny=ux/len,support=(Math.Abs(nx)*size.Width+Math.Abs(ny)*size.Height)/2;
            foreach(double t in new[]{.5,.4,.6,.3,.7,.2,.8,.12,.88})foreach(int side in new[]{1,-1})foreach(double gap in new[]{4.0,7.0,11.0,16.0})
                Consider(new((float)(a.X+t*ux+side*nx*(support+gap)),(float)(a.Y+t*uy+side*ny*(support+gap))),Math.Abs(t-.5)*24+gap*.5);
        }
        if(double.IsPositiveInfinity(bestScore))throw new InvalidDataException("Reviewed dimension has ambiguous target or insufficient clearance: "+attribute);
        occupied.Add(best);Placements.Add(new("dimension",value,best.X,best.Y,best.Width,best.Height));
        DimensionBindings.Add(new(attribute,value,a.X,a.Y,b.X,b.Y,best.X,best.Y,best.Width,best.Height,bestTarget,bestOther));
    }
}
