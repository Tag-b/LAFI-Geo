using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using HilbertAligned;

namespace HilbertText;

public record Pixel(float X,float Y);
public record ProjectionPanel(string View,float CenterX,float CenterY,double Scale,double CenterU,double CenterV);
public record ProjectionStroke(string Id,string View,string Role,V[] World,Pixel[] Pixels,bool Dashed);
public record ProjectionDimension(string Attribute,string View,V From,V To,Pixel FromPixel,Pixel ToPixel,string PrintedValue,
    Pixel? DimensionFrom=null,Pixel? DimensionTo=null,Pixel? LabelCenter=null,string? PrintedLabel=null);
public record OrthographicImage(byte[] Png,List<Placement> Placements,List<ProjectionPanel> Panels,List<ProjectionStroke> Strokes,List<ProjectionDimension> Dimensions);

public static class ThreeViews
{
    public static readonly Family[] Catalog = [
        new("three_view_cylinder","orthographic_views",[383,390]),
        new("three_view_cone","orthographic_views",[387]),
        new("three_view_cuboid","orthographic_views",[]),
        new("three_view_triangular_prism","orthographic_views",[391,392]),
        new("three_view_cone_cylinder","orthographic_views",[384,385])
    ];
    public static bool IsFamily(string id)=>id.StartsWith("three_view_");
    public static Dictionary<string,string> Names(string family)=>family=="three_view_cone_cylinder"?new(){{"A","O"},{"B","P"},{"P","Q"}}:new();
    public const int CylinderRadialVariantCount=6;
    public const int RadialVariantCount=6;
    public static readonly string[] RadialFamilies=["three_view_cylinder","three_view_cone","three_view_cone_cylinder"];
    public static bool HasRadialVariants(string family)=>RadialFamilies.Contains(family);
    public static int? BalancedRadialVariant(string family,int accepted)=>HasRadialVariants(family)?accepted%RadialVariantCount:null;
    public static string CylinderRadialVariantName(int variant)=>
        new[]{"front_diameter","front_radius","side_diameter","side_radius","top_diameter","top_radius"}[variant];
    public static Scene Create(string family,Random rng,int? radialVariant=null)
    {
        string original=family switch{
            "three_view_cylinder"=>"cylinder","three_view_cone"=>"cone","three_view_cuboid"=>"cuboid",
            "three_view_triangular_prism"=>"equilateral_prism","three_view_cone_cylinder"=>"cone_cylinder",_=>throw new ArgumentException(family)};
        Scene s;int attempts=0;
        while(true)
        {
            s=Templates.Create(original,rng,0,.35);
            double[] extents=family is "three_view_cuboid" or "three_view_triangular_prism"?
                [s.Points.Max(p=>p.Position.X)-s.Points.Min(p=>p.Position.X),s.Points.Max(p=>p.Position.Y)-s.Points.Min(p=>p.Position.Y),s.Points.Max(p=>p.Position.Z)]:
                [2*s.Solids[0].Parameters[0],2*s.Solids[0].Parameters[0],s.Points.Max(p=>p.Position.Z)];
            if(extents.Max()/extents.Min()<=3)break;
            if(++attempts>100)throw new InvalidDataException("Could not sample legible orthographic proportions");
        }
        TextConditions.ResetVariables(s);s.Parameters["three_view"]=1;
        int radial=HasRadialVariants(family)?radialVariant??rng.Next(RadialVariantCount):-1;
        if(HasRadialVariants(family)){
            if(radial<0||radial>=RadialVariantCount)throw new ArgumentOutOfRangeException(nameof(radialVariant));
            s.Parameters["orthographic_radial_variant"]=radial;
            if(family=="three_view_cylinder")s.Parameters["cylinder_radial_variant"]=radial;
        }
        if(family=="three_view_triangular_prism")
        {
            var keep=new HashSet<string>{"LengthOfLine(AB)","HeightOfTriangularPrism(ABC,DEF)"};
            s.Measures.RemoveAll(m=>!keep.Contains(m.Attribute));
            s.Clauses.RemoveAll(c=>c.Text=="Collinear(AMB)"||c.Evidence=="visible_right_angle"||(c.Evidence=="visible_dimension"&&!keep.Contains(TextConditions.Left(c.Text))));
            s.Points.RemoveAll(p=>p.Name=="M");s.Marks.Clear();
        }
        // A cone side view only prints its perpendicular height and base diameter.
        s.Measures.RemoveAll(m=>m.Attribute.StartsWith("Busbar"));
        s.Clauses.RemoveAll(c=>c.Text.StartsWith("Equal(Busbar"));
        // One printed shared-base size is sufficient: Cylinder(A,B) and
        // Cone(B,P) already use the same physical interface circle B.
        if(family=="three_view_cone_cylinder"){
            s.Measures.RemoveAll(m=>m.Attribute=="RadiusOfCircle(B)");
            s.Clauses.RemoveAll(c=>c.Text.StartsWith("Equal(RadiusOfCircle(B),"));
        }
        for(int i=0;i<s.Measures.Count;i++)
        {
            var m=s.Measures[i];if(!m.Attribute.StartsWith("RadiusOfCircle"))continue;
            if(HasRadialVariants(family)){
                bool diameter=radial%2==0;
                string centre=family=="three_view_cone_cylinder"?"A":family=="three_view_cylinder"&&radial/2!=2?"P":"O";
                var baseCircle=s.Circles.Single(c=>c.Name==centre);
                V direction=radial/2==1?new(0,1,0):new(1,0,0);
                string attribute=$"{(diameter?"Diameter":"Radius")}OfCircle({centre})";
                double value=baseCircle.Radius*(diameter?2:1);
                s.Measures[i]=m with{Attribute=attribute,Value=value,
                    From=baseCircle.Center+direction*(diameter?-baseCircle.Radius:0),
                    To=baseCircle.Center+direction*baseCircle.Radius,Prefix=""};
                int clause=s.Clauses.FindIndex(c=>c.Text.StartsWith($"Equal({m.Attribute},"));
                s.Clauses[clause]=s.Clauses[clause] with{Text=$"Equal({attribute},{TextConditions.Num(value)})"};
                continue;
            }
            string attr=m.Attribute.Replace("RadiusOfCircle","DiameterOfCircle");
            var circle=s.Circles.First(c=>c.Name==TextConditions.Args(m.Attribute)[0]);
            V from=circle.Center+new V(-circle.Radius,0,0),to=circle.Center+new V(circle.Radius,0,0);
            s.Measures[i]=m with{Attribute=attr,Value=2*m.Value,From=from,To=to,Prefix="d = "};
            int j=s.Clauses.FindIndex(c=>c.Text.StartsWith($"Equal({m.Attribute},"));
            s.Clauses[j]=s.Clauses[j] with{Text=$"Equal({attr},{TextConditions.Num(2*m.Value)})"};
        }
        for(int i=0;i<s.Clauses.Count;i++)
        {
            var c=s.Clauses[i];
            if(c.Evidence=="visible_equal_lengths")c=c with{Evidence="orthographic_equal_ticks",DrawIds=["top:tick_AB","top:tick_BC","top:tick_CA"]};
            s.Clauses[i]=c;
        }
        return s;
    }

    public static OrthographicImage Render(Scene s,string family,int width,int height,bool visual)
    {
        using var bmp=new Bitmap(width,height);using var g=Graphics.FromImage(bmp);
        g.Clear(Color.White);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var ink=new Pen(Color.FromArgb(40,48,57),visual?1.6f:1.9f);
        using var dimPen=new Pen(Color.FromArgb(55,64,75),1.1f);
        using var font=new Font(visual?"Cambria":"Times New Roman",visual?22:21,FontStyle.Regular,GraphicsUnit.Pixel);
        var placements=new List<Placement>();var panels=new List<ProjectionPanel>();var strokes=new List<ProjectionStroke>();var bindings=new List<ProjectionDimension>();
        bool radialRound=HasRadialVariants(family)&&s.Parameters.ContainsKey("orthographic_radial_variant");
        bool radialAbove=family=="three_view_cylinder";
        double minX,maxX,minY,maxY,minZ,maxZ;
        if(family is "three_view_cuboid" or "three_view_triangular_prism")
        {
            minX=s.Points.Min(p=>p.Position.X);maxX=s.Points.Max(p=>p.Position.X);
            minY=s.Points.Min(p=>p.Position.Y);maxY=s.Points.Max(p=>p.Position.Y);minZ=0;maxZ=s.Points.Max(p=>p.Position.Z);
        }
        else
        {
            double r=s.Solids[0].Parameters[0];minX=minY=-r;maxX=maxY=r;minZ=0;maxZ=s.Points.Max(p=>p.Position.Z);
        }
        double scale=Math.Min(200/Math.Max(maxX-minX,maxY-minY),180/Math.Max(maxZ-minZ,maxY-minY));
        if(radialRound)scale=Math.Min(180/(maxX-minX),170/(maxZ-minZ));
            foreach(string view in new[]{"front","side","top"})
            panels.Add(new(view,view=="side"?width*.75f:width*.25f,view=="top"?height*.75f:radialRound?height*(radialAbove?.32f:.29f):height*.25f,scale,
                view=="side"?(minY+maxY)/2:(minX+maxX)/2,view=="top"?(minY+maxY)/2:(minZ+maxZ)/2));
        Pixel Project(V p,string view)
        {
            var panel=panels.Single(v=>v.View==view);double u=view=="side"?p.Y:p.X,v=view=="top"?p.Y:p.Z;
            return new((float)(panel.CenterX+(u-panel.CenterU)*panel.Scale),(float)(panel.CenterY-(v-panel.CenterV)*panel.Scale));
        }
        void Put(string text,float cx,float cy,string kind)
        {
            var size=g.MeasureString(text,font,new PointF(),StringFormat.GenericTypographic);
            var box=new RectangleF(cx-size.Width/2-2,cy-size.Height/2-1,size.Width+4,size.Height+2);
            if(box.Left<12||box.Right>width-12||box.Top<12||box.Bottom>height-12||placements.Any(p=>box.IntersectsWith(new(p.X-3,p.Y-3,p.Width+6,p.Height+6))))throw new InvalidDataException("Orthographic label collision");
            placements.Add(new(kind,text,box.X,box.Y,box.Width,box.Height));
        }
        void Stroke(string view,string id,string role,V[] world,bool dashed=false)
        {
            var points=world.Select(p=>Project(p,view)).ToArray();var audit=new ProjectionStroke(view+":"+id,view,role,world,points,dashed);strokes.Add(audit);
            using var pen=(Pen)ink.Clone();if(dashed){pen.DashStyle=DashStyle.Custom;pen.DashPattern=[4,3];}
            g.DrawLines(pen,points.Select(p=>new PointF(p.X,p.Y)).ToArray());
        }
        void Circle(V center,double radius)
        {
            var points=Enumerable.Range(0,97).Select(i=>center+new V(radius*Math.Cos(i*2*Math.PI/96),radius*Math.Sin(i*2*Math.PI/96),0)).ToArray();
            Stroke("top","outline","base_circle",points);
        }
        if(family is "three_view_cylinder" or "three_view_cone" or "three_view_cone_cylinder")
        {
            double r=s.Solids[0].Parameters[0],h=maxZ;bool cone=family=="three_view_cone",stack=family=="three_view_cone_cylinder";
            foreach(string view in new[]{"front","side"})
            {
                V P(double u,double z)=>view=="front"?new(u,0,z):new(0,u,z);
                V[] poly=cone?[P(-r,0),P(r,0),P(0,h),P(-r,0)]:stack?[P(-r,0),P(r,0),P(r,s.Solids[0].Parameters[1]),P(0,h),P(-r,s.Solids[0].Parameters[1]),P(-r,0)]:[P(-r,0),P(r,0),P(r,h),P(-r,h),P(-r,0)];
                Stroke(view,"outline","silhouette",poly);
                Stroke(view,"axis","axis",[P(0,-h*.04),P(0,h*1.04)],true);
                if(stack){double ch=s.Solids[0].Parameters[1];Stroke(view,"interface","shared_base",[P(-r,ch),P(r,ch)]);}
            }
            Circle(new(0,0,0),r);
            Stroke("top","axis_x","axis",[new(-r*1.08,0,0),new(r*1.08,0,0)],true);
            Stroke("top","axis_y","axis",[new(0,-r*1.08,0),new(0,r*1.08,0)],true);
            if(radialRound){var c=Project(new(0,0,0),"top");g.FillEllipse(Brushes.Black,c.X-2.5f,c.Y-2.5f,5,5);}
        }
        else
        {
            string front=family=="three_view_cuboid"?"ABFEA":"ABEDA",side=family=="three_view_cuboid"?"ADHEA":"ACFDA",top=family=="three_view_cuboid"?"ABCDA":"ABCA";
            Stroke("front","outline","silhouette",front.Select(c=>s.P(c.ToString())).ToArray());
            Stroke("side","outline","silhouette",side.Select(c=>s.P(c.ToString())).ToArray());
            Stroke("top","outline","base_polygon",top.Select(c=>s.P(c.ToString())).ToArray());
            if(family=="three_view_triangular_prism")
            {
                Stroke("front","hidden_edge","hidden_edge",[s.P("C"),s.P("F")],true);
                foreach(string edge in new[]{"AB","BC","CA"})
                {
                    V a=s.P(edge[0].ToString()),b=s.P(edge[1].ToString()),mid=(a+b)*.5,delta=b-a;
                    V cross=new V(-delta.Y,delta.X,0)*(5/scale/delta.Norm);Stroke("top","tick_"+edge,"equal_length_tick",[mid-cross,mid+cross]);
                }
            }
        }
        foreach(var panel in panels)Put(panel.View switch{"front"=>"Front view","side"=>"Side view",_=>"Top view"},panel.CenterX,panel.View=="top"?height*(radialRound ? .56f : .53f):32,"view_title");
        foreach(var m in s.Measures)
        {
            string view=m.Attribute.StartsWith("Diameter")?"top":m.Attribute=="LengthOfLine(AD)"?"side":m.Attribute=="LengthOfLine(AB)"&&family=="three_view_triangular_prism"?"top":"front";
            bool radialMeasure=m.Attribute.StartsWith("DiameterOfCircle")||m.Attribute.StartsWith("RadiusOfCircle");
            if(radialRound&&radialMeasure)view=new[]{"front","side","top"}[(int)s.Parameters["orthographic_radial_variant"]/2];
            var a=Project(m.From,view);var b=Project(m.To,view);
            bool horizontal=Math.Abs(a.Y-b.Y)<.01;
            PointF da,db,label;
            if(horizontal)
            {
                float boundary=(float)(panels.Single(p=>p.View==view).CenterY+((view=="top"?maxY-minY:maxZ-minZ)*scale)/2+22);
                if(radialRound&&view!="top")boundary=(float)(panels.Single(p=>p.View==view).CenterY+(radialAbove?-1:1)*(maxZ-minZ)*scale/2+(radialAbove?-28:28));
                da=new(a.X,boundary);db=new(b.X,boundary);label=new((da.X+db.X)/2,boundary+(radialRound&&view!="top"&&radialAbove?-20:20));
            }
            else
            {
                double extent=(maxX-minX)*scale/2;float x=(float)(panels.Single(p=>p.View==view).CenterX+extent+22);
                if(radialRound)x=(float)(panels.Single(p=>p.View==view).CenterX-extent-28);
                da=new(x,a.Y);db=new(x,b.Y);label=new(x+(radialRound?-35:48),(a.Y+b.Y)/2);
            }
            string printed=m.Prefix+m.PrintedValue;Put(printed,label.X,label.Y,"dimension");
            bindings.Add(new(m.Attribute,view,m.From,m.To,a,b,m.PrintedValue,new(da.X,da.Y),new(db.X,db.Y),new(label.X,label.Y),printed));
            g.DrawLine(dimPen,a.X,a.Y,da.X,da.Y);g.DrawLine(dimPen,b.X,b.Y,db.X,db.Y);g.DrawLine(dimPen,da,db);
            if(radialRound){using var arrows=new Pen(dimPen.Color,1.2f);using var cap=new AdjustableArrowCap(3.5f,4,true);arrows.CustomStartCap=cap;arrows.CustomEndCap=cap;g.DrawLine(arrows,da,db);
                if(radialMeasure&&m.Attribute.StartsWith("Radius"))g.FillEllipse(Brushes.Black,a.X-2.5f,a.Y-2.5f,5,5);
            }
            else if(horizontal){g.DrawLine(dimPen,da.X,da.Y-4,da.X,da.Y+4);g.DrawLine(dimPen,db.X,db.Y-4,db.X,db.Y+4);}
            else{g.DrawLine(dimPen,da.X-4,da.Y,da.X+4,da.Y);g.DrawLine(dimPen,db.X-4,db.Y,db.X+4,db.Y);}
        }
        foreach(var p in placements){g.FillRectangle(Brushes.White,p.X,p.Y,p.Width,p.Height);using var brush=new SolidBrush(Color.FromArgb(30,36,44));g.DrawString(p.Text,font,brush,p.X+2,p.Y+1,StringFormat.GenericTypographic);}
        using var ms=new MemoryStream();bmp.Save(ms,ImageFormat.Png);return new(ms.ToArray(),placements,panels,strokes,bindings);
    }
}
