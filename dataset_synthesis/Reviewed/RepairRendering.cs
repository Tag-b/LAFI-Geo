using System.Drawing;
using System.Drawing.Drawing2D;

namespace HilbertReviewedV11;

public sealed partial class Drawing
{
    public void ClearLines(){g.Clear(Color.White);g.Flush();}

    public void CylinderOpaqueFill(float cx,float top,float rx,float height,float ratio)
    {
        using var brush=new SolidBrush(Color.FromArgb(248,248,248));float ry=rx*ratio;
        g.FillRectangle(brush,cx-rx,top,2*rx,height);
        g.FillEllipse(brush,cx-rx,top-ry,2*rx,2*ry);
        g.FillEllipse(brush,cx-rx,top+height-ry,2*rx,2*ry);
    }

    public void FaceDimension(PointF a,PointF b,double value,int style,float fraction,bool radius)
    {
        if(Math.Abs(a.Y-b.Y)>1e-5)throw new InvalidDataException("Expected horizontal circle-face span");
        Text(F(value),new(a.X+(b.X-a.X)*fraction,a.Y),"face_dimension");
        var label=Labels[^1];float gapLeft=label.X-7,gapRight=label.X+label.Width+7;
        if(gapLeft<a.X+4||gapRight>b.X-4)throw new InvalidDataException($"Circle-face number {value} does not fit span {a} -> {b}; gap {gapLeft}..{gapRight}");
        using var left=new Pen(Color.FromArgb(45,45,45),1.25f);
        using var right=new Pen(Color.FromArgb(45,45,45),1.25f);
        using var cap=new AdjustableArrowCap(3,4,true);
        if(style==1){left.CustomStartCap=cap;right.CustomEndCap=cap;}
        g.DrawLine(left,a,new(gapLeft,a.Y));g.DrawLine(right,new(gapRight,a.Y),b);
        if(style==2){Line(new(a.X,a.Y-4),new(a.X,a.Y+4),thickness:1.25f);Line(new(b.X,b.Y-4),new(b.X,b.Y+4),thickness:1.25f);}
        if(radius){using var brush=new SolidBrush(Color.FromArgb(35,35,35));g.FillEllipse(brush,a.X-2,a.Y-2,4,4);}
    }

    public void EqualTick(PointF a,PointF b)
    {
        float dx=b.X-a.X,dy=b.Y-a.Y,len=MathF.Sqrt(dx*dx+dy*dy);
        float nx=-dy/len*5,ny=dx/len*5;var mid=new PointF((a.X+b.X)/2,(a.Y+b.Y)/2);
        Line(new(mid.X-nx,mid.Y-ny),new(mid.X+nx,mid.Y+ny),thickness:1.6f);
    }

    public static PointF CavityProject(V v,float scale=24)=>new(260+(float)(v.X+.55*v.Y)*scale,640-(float)(v.Z+1.2*v.Y)*scale);

    public void OpaqueCavity(double side,double radius,bool cut)
    {
        // Exact constructive solid geometry, parallel rays. t is world Y and
        // increases away from the viewer. Keep only the first remaining solid.
        const double ax=.55,az=1.2;double scale=240/side;
        var centre=new V(side/2,side/2,side);
        Color Ray(double px,double py){
            double u=(px-260)/scale,v=(640-py)/scale;
            double tx=(u-side)/ax,tz=(v-side)/az;
            double near=Math.Max(0,Math.Max(tx,tz)),far=Math.Min(side,Math.Min(u/ax,v/az));
            if(near>far)return Color.White;
            var hit=new V(u-ax*near,near,v-az*near);
            double dx=hit.X-centre.X,dy=hit.Y-centre.Y,dz=hit.Z-centre.Z;
            if(cut&&dx*dx+dy*dy+dz*dz<radius*radius-1e-8){
                double ox=u-centre.X,oy=-centre.Y,oz=v-centre.Z;
                double aa=ax*ax+1+az*az,bb=2*(-ax*ox+oy-az*oz),cc=ox*ox+oy*oy+oz*oz-radius*radius;
                double disc=bb*bb-4*aa*cc;if(disc<0)throw new InvalidDataException("Ray inside sphere without intersection");
                double exit=(-bb+Math.Sqrt(disc))/(2*aa);
                if(exit>far+1e-8)return Color.White;
                hit=new(u-ax*exit,exit,v-az*exit);
                // Concave surface normal points toward the removed sphere.
                double nx=(centre.X-hit.X)/radius,ny=(centre.Y-hit.Y)/radius,nz=(centre.Z-hit.Z)/radius;
                double light=Math.Clamp(.82+.18*(-nx*.3-ny*.55+nz*.78),.64,1);
                return Color.FromArgb((int)(246*light),(int)(249*light),(int)(252*light));
            }
            return near==0?Color.FromArgb(244,246,248):tx>=tz?Color.FromArgb(229,234,239):Color.FromArgb(251,252,253);
        }
        g.Flush();
        for(int y=110;y<=642;y++)for(int x=258;x<=634;x++){
            int rr=0,gg=0,bb=0;
            foreach(double sy in new[]{.25,.75})foreach(double sx in new[]{.25,.75}){var c=Ray(x+sx,y+sy);rr+=c.R;gg+=c.G;bb+=c.B;}
            Bitmap.SetPixel(x,y,Color.FromArgb(rr/4,gg/4,bb/4));
        }
        var p=new Dictionary<char,V>{{'A',new(0,0,0)},{'B',new(side,0,0)},{'C',new(side,side,0)},{'D',new(0,side,0)},{'E',new(0,0,side)},{'F',new(side,0,side)},{'G',new(side,side,side)},{'H',new(0,side,side)}};
        foreach(var edge in new[]{"AB","BC","CG","GH","HE","EA","EF","FG","BF"})Line(CavityProject(p[edge[0]],(float)scale),CavityProject(p[edge[1]],(float)scale));
        if(cut){
            Path(Enumerable.Range(0,181).Select(i=>{double a=2*Math.PI*i/180;return CavityProject(new(centre.X+radius*Math.Cos(a),centre.Y+radius*Math.Sin(a),side),(float)scale);}).ToArray());
            // One dashed great-circle section clarifies concavity. Only draw
            // the portion that is the same first material hit as the renderer;
            // no auxiliary curve may pass through the opaque cube wall.
            using var sectionPen=new Pen(Color.FromArgb(100,110,120),1.15f){DashPattern=[4,4]};
            var guide=new List<PointF>();void FlushGuide(){if(guide.Count>1)g.DrawLines(sectionPen,guide.ToArray());guide.Clear();}
            for(int i=0;i<=180;i++){
                double a=Math.PI*i/180;var world=new V(centre.X+radius*Math.Cos(a),centre.Y,side-radius*Math.Sin(a));
                double u=world.X+ax*world.Y,v=world.Z+az*world.Y;
                double near=Math.Max(0,Math.Max((u-side)/ax,(v-side)/az)),far=Math.Min(side,Math.Min(u/ax,v/az));
                double ex=u-ax*near-centre.X,ey=near-centre.Y,ez=v-az*near-centre.Z;
                double nx=world.X-centre.X,ny=world.Y-centre.Y,nz=world.Z-centre.Z;
                bool visible=near<=world.Y+1e-8&&world.Y<=far+1e-8&&ex*ex+ey*ey+ez*ez<=radius*radius+1e-8&&(-ax*nx+ny-az*nz)>=0;
                var point=CavityProject(world,(float)scale);
                if(visible)guide.Add(point);else FlushGuide();
            }
            FlushGuide();
        }
    }
}

public static partial class Program
{
    static void RepairTPrism(Sample s,Dictionary<string,V> fullPoints,float scale,double unit=3,double depth=5)
    {
        // The full T topology remains in the parser target. Hilbert #220's
        // basic-block + x4 goal is a different annotation scope.
        var spec=WholeTAnnotations.Create(unit,depth,false);
        s.Target=spec.Target.ToDictionary(kv=>kv.Key,kv=>kv.Value.ToList());
        s.Geometry=spec.Geometry.ToList();
        string boundary="ABCDEFGH";
        for(int i=1;i<boundary.Length;i++){
            var a=fullPoints[boundary[i].ToString()];var b=fullPoints[boundary[(i+1)%boundary.Length].ToString()];
            s.D.EqualTick(P(a,scale,210,570),P(b,scale,210,570));
        }
        s.Q("LengthOfLine(AH)",unit,"front_short_edge",P(fullPoints["A"],scale,210,570),P(fullPoints["H"],scale,210,570),25);
        s.Q("HeightOfPrism(U,V)",depth,"extrusion_length",P(fullPoints["B"],scale,210,570),P(fullPoints["J"],scale,210,570),28);
        s.GoalForReviewOnly=null;
        s.RepairAudit["t_whole_prism"]=spec.Audit;

    }
}
