using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text.RegularExpressions;

namespace HilbertAligned;

public record V(double X, double Y, double Z)
{
    public static V operator +(V a,V b)=>new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
    public static V operator -(V a,V b)=>new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
    public static V operator *(V a,double b)=>new(a.X*b,a.Y*b,a.Z*b);
    public double Norm=>Math.Sqrt(X*X+Y*Y+Z*Z);
}
public record Stroke(V[] Points, bool Dashed=false);
public record NamedPoint(string Name,V Position);
public record Clause(string Section,string Text,string Evidence,string[] DrawIds);
public record Measure(string Attribute,double Value,V From,V To,string Prefix="",double Offset=18,string? DisplayValue=null)
{
    public string PrintedValue=>DisplayValue??Value.ToString("0.##########",CultureInfo.InvariantCulture);
}
public record VisibleText(string Text,V At,string Kind);
public record Solid(string Type,string[] Names,double[] Parameters,V Origin);
public record PlaneInfo(string Name,string Vertices);
public record CircleInfo(string Name,V Center,double Radius,string[] RimPoints);
public record Mark(V At,V Along,V Other,string Kind);
public record Placement(string Kind,string Text,float X,float Y,float Width,float Height);

public sealed class Scene
{
    public double ViewYaw {get;set;}
    public double ViewElevation {get;set;}
    public List<NamedPoint> Points {get;}=[];
    public List<Stroke> Strokes {get;}=[];
    public List<Clause> Clauses {get;}=[];
    public List<Measure> Measures {get;}=[];
    public List<VisibleText> Texts {get;}=[];
    public List<Solid> Solids {get;}=[];
    public List<PlaneInfo> Planes {get;}=[];
    public List<CircleInfo> Circles {get;}=[];
    public List<Mark> Marks {get;}=[];
    public List<string> Repairs {get;}=[];
    public List<ReviewNetEdge> ReviewNetEdges {get;}=[];
    public Dictionary<string,string> ReviewNetVertices {get;}=[];
    public Dictionary<string,double> Parameters {get;}=[];
    public V P(string name)=>Points.Single(p=>p.Name==name).Position;
    public void Point(string name,V p)
    {
        var old=Points.SingleOrDefault(x=>x.Name==name);
        if(old is not null){if((old.Position-p).Norm>1e-7)throw new Exception("Conflicting point "+name);return;}
        Points.Add(new(name,p));
    }
    public void Edge(string a,string b,bool hidden=false)=>Line(P(a),P(b),hidden);
    public void Line(V a,V b,bool hidden=false)=>Strokes.Add(new([a,b],hidden));
    public void Fact(string text,string evidence="solid_convention",params string[] ids)=>Clauses.Add(new("image_cdl",text,evidence,ids));
    public void Construct(string text)=>Clauses.Add(new("construction_cdl",text,"diagram_topology",[]));
    public void Shape(string vertices)
    {
        var sides=Enumerable.Range(0,vertices.Length).Select(i=>$"{vertices[i]}{vertices[(i+1)%vertices.Length]}");
        Construct($"Shape({string.Join(',',sides)})");
    }
    public void Plane(string name,string vertices,bool show=true)
    {
        Planes.Add(new(name,vertices)); Construct($"Coplanar({name},{vertices})");
        if(show) Texts.Add(new(name,vertices.Select(x=>P(x.ToString())).Aggregate(new V(0,0,0),(a,b)=>a+b)*(1.0/vertices.Length),"plane_name"));
    }
    public void Dim(string attr,double value,V a,V b,string prefix="",double offset=18)
    {
        Measures.Add(new(attr,value,a,b,prefix,offset));
        Fact($"Equal({attr},{value.ToString("0.##########",CultureInfo.InvariantCulture)})","visible_dimension",$"dim:{Measures.Count-1}");
    }
    public void Length(string a,string b,double? value=null,double offset=18)=>Dim($"LengthOfLine({a}{b})",value??(P(a)-P(b)).Norm,P(a),P(b),"",offset);
    public void Relation(string clause,string glyph,V at)
    {
        Texts.Add(new(glyph,at,"relation_symbol"));Fact(clause,"visible_relation_symbol",$"text:{Texts.Count-1}");
    }
    public void RightAngle(string a,string o,string b)
    {
        Marks.Add(new(P(o),P(a)-P(o),P(b)-P(o),"right_angle"));
        Fact($"Equal(MeasureOfAngle({a}{o}{b}),90)","visible_right_angle",$"mark:{Marks.Count-1}");
    }
    public void Ring(string center,V c,double r,string[]? rim=null,bool declare=true,bool backDashed=true)
    {
        const int n=80;
        // The back half is dashed; separate halves prevent a closing chord.
        for(int half=0;half<2;half++)
        {
            var pts=Enumerable.Range(0,n/2+1).Select(i=>{double t=(half*Math.PI)+i*Math.PI/(n/2)-ViewYaw;return c+new V(r*Math.Cos(t),r*Math.Sin(t),0);}).ToArray();
            Strokes.Add(new(pts,half==0&&backDashed));
        }
        if(declare)
        {
            Circles.Add(new(center,c,r,rim??[]));
            Construct($"Cocircular({center}{((rim?.Length??0)>0?","+string.Concat(rim!):"")})");
        }
    }
    public object Target(Dictionary<string,string> names)=> new {
        construction_cdl=Clauses.Where(x=>x.Section=="construction_cdl").Select(x=>Rename(x.Text,names)).Distinct().ToArray(),
        text_cdl=Array.Empty<string>(),
        image_cdl=Clauses.Where(x=>x.Section=="image_cdl").Select(x=>Rename(x.Text,names)).Distinct().ToArray()
    };
    public static string Rename(string text,Dictionary<string,string> names)=>Regex.Replace(text,@"\b[A-Z]+\b",m=>string.Concat(m.Value.Select(c=>names.GetValueOrDefault(c.ToString(),c.ToString()))));
    public Dictionary<string,string> Names(Random rng)
    {
        var keys=Points.Select(x=>x.Name).Concat(Planes.Select(x=>x.Name)).Concat(Circles.Select(x=>x.Name)).Distinct().Order().ToArray();
        if(keys.Any(x=>x.Length!=1)||keys.Length>26)throw new Exception("Only single letter Hilbert names are supported");
        var letters="ABCDEFGHIJKLMNOPQRSTUVWXYZ".Select(x=>x.ToString()).OrderBy(_=>rng.Next()).ToArray();
        return keys.Select((k,i)=>(k,letters[i])).ToDictionary(x=>x.k,x=>x.Item2);
    }
}

public sealed partial class Renderer
{
    public List<Placement> Placements {get;}=[];
    public List<Placement> ProtectedRegions {get;}=[];
    private readonly List<RectangleF> occupied=[];
    private readonly List<RectangleF> blocked=[];
    private readonly List<(PointF A,PointF B)> segments=[];
    private readonly double yaw,elevation;
    private double scale,dx,dy;
    private readonly int width,height;
    private Graphics g=null!;
    private Font pointFont=null!,numberFont=null!,relationFont=null!;
    private Color ink;
    public Renderer(int width,int height,double yaw,double elevation){this.width=width;this.height=height;this.yaw=yaw;this.elevation=elevation;}
    private PointF Raw(V v){var q=new PointF((float)(v.X*Math.Cos(yaw)-v.Y*Math.Sin(yaw)),(float)(-(v.Z*Math.Cos(elevation)+(v.X*Math.Sin(yaw)+v.Y*Math.Cos(yaw))*Math.Sin(elevation))));return NaturalPolicy.Horizontal?new(-q.Y,q.X):q;}
    private PointF Project(V v){var p=Raw(v);return new((float)(p.X*scale+dx),(float)(p.Y*scale+dy));}
    public byte[] Render(Scene scene,Dictionary<string,string> names,bool visual,Random rng)
    {
        using var bmp=new Bitmap(width,height);g=Graphics.FromImage(bmp);using(g)
        {
            g.Clear(Color.White);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            ink=visual?Color.FromArgb(39,49,58):Color.FromArgb(40,48,57);
            string font=visual?"Cambria":"Times New Roman";
            pointFont=new Font(font,visual?21:20,FontStyle.Italic,GraphicsUnit.Pixel);
            numberFont=new Font(font,visual?21:20,FontStyle.Regular,GraphicsUnit.Pixel);
            relationFont=new Font("Cambria",20,FontStyle.Regular,GraphicsUnit.Pixel);
            using(pointFont)using(numberFont)using(relationFont)
            {
                var all=scene.Strokes.SelectMany(s=>s.Points).Concat(scene.Points.Select(x=>x.Position)).ToArray();
                var raw=all.Select(Raw).ToArray();
                double minX=raw.Min(p=>p.X),maxX=raw.Max(p=>p.X),minY=raw.Min(p=>p.Y),maxY=raw.Max(p=>p.Y);
                scale=Math.Min((width-180)/Math.Max(1,maxX-minX),(height-150)/Math.Max(1,maxY-minY));
                dx=width/2.0-(minX+maxX)*scale/2;dy=height/2.0-(minY+maxY)*scale/2;
                var relations=scene.Texts.Where(t=>t.Kind=="relation_symbol").ToArray();
                int footer=relations.Length*38;
                if(footer>0)
                {
                    scale=Math.Min((width-180)/Math.Max(1,maxX-minX),(height-150-footer)/Math.Max(1,maxY-minY));
                    dx=width/2.0-(minX+maxX)*scale/2;dy=(height-footer)/2.0-(minY+maxY)*scale/2;
                }
                CheckProjection(scene);
                DrawPlaneWindows(scene);
                float thickness=visual?1.6f:1.9f;
                foreach(var s in scene.Strokes)
                {
                    var pts=s.Points.Select(Project).ToArray();using var pen=new Pen(ink,thickness);
                    if(s.Dashed){pen.DashStyle=DashStyle.Custom;pen.DashPattern=[3,3];}
                    g.DrawLines(pen,pts);
                    for(int i=1;i<pts.Length;i++)segments.Add((pts[i-1],pts[i]));
                }
                foreach(var m in scene.Marks)
                {
                    var o=Project(m.At);var a=Project(m.At+m.Along);var b=Project(m.At+m.Other);
                    var u=Unit(a.X-o.X,a.Y-o.Y);var v=Unit(b.X-o.X,b.Y-o.Y);float z=10;
                    var corners=new PointF[]{o,new(o.X+z*u.X,o.Y+z*u.Y),new(o.X+z*(u.X+v.X),o.Y+z*(u.Y+v.Y)),new(o.X+z*v.X,o.Y+z*v.Y)};
                    using var shade=new SolidBrush(Color.FromArgb(220,238,240));g.FillPolygon(shade,corners);
                    using var pen=new Pen(ink,1.3f);g.DrawLines(pen,corners[1..]);
                    var region=RectangleF.FromLTRB(corners.Min(p=>p.X)-2,corners.Min(p=>p.Y)-2,corners.Max(p=>p.X)+2,corners.Max(p=>p.Y)+2);
                    blocked.Add(region);ProtectedRegions.Add(new("right_angle","",region.X,region.Y,region.Width,region.Height));
                }
                foreach(var p in scene.Points.Where(_=>PlaneConfigurations.ShowsVertices(scene)))
                {
                    var q=Project(p.Position);var region=new RectangleF(q.X-4,q.Y-4,8,8);blocked.Add(region);ProtectedRegions.Add(new("point_anchor",Scene.Rename(p.Name,names),region.X,region.Y,region.Width,region.Height));
                }
                foreach(var group in NaturalPolicy.PointGroups(scene).Where(_=>PlaneConfigurations.ShowsVertices(scene)))
                {
                    var p=group[0];var q=Project(p.Position);using var brush=new SolidBrush(ink);
                    if(!NaturalPolicy.Unlabeled||scene.Circles.Any(c=>(c.Center-p.Position).Norm<1e-7))g.FillEllipse(brush,q.X-2,q.Y-2,4,4);
                    if(!NaturalPolicy.Unlabeled)
                    {
                        // Keep ordinary names beside their actual centre.
                        // A shared centre can name different-radius circles;
                        // moving those names to the rims invents point locations.
                        var label=string.Join(", ",group.Select(x=>Scene.Rename(x.Name,names)).Distinct());
                        Put(label,q,pointFont,"point_name",20,true);
                    }
                }
                foreach(var t in scene.Texts.Where(t=>!NaturalPolicy.Unlabeled||t.Kind!="plane_name"))
                {
                    if(t.Kind=="relation_symbol")
                    {
                        int index=Array.IndexOf(relations,t);float lineY=height-footer+index*38+17;
                        Put(Scene.Rename(t.Text,names),new(width/2,lineY),relationFont,t.Kind,1,false,p=>p.Y>=height-footer+index*38+2&&p.Y<=height-footer+(index+1)*38-2);
                        continue;
                    }
                    var plane=t.Kind=="plane_name"?scene.Planes.FirstOrDefault(p=>p.Name==t.Text):null;
                    PointF[]? polygon=plane?.Vertices.Select(c=>Project(scene.P(c.ToString()))).ToArray();
                    if(PlaneConfigurations.Is(scene)&&plane is not null&&polygon is not null)
                    {
                        PutPlaneWindowName(scene,plane,polygon,Scene.Rename(t.Text,names));
                        continue;
                    }
                    Put(t.Kind=="plane_name"?ReviewPolicy.PlaneText(Scene.Rename(t.Text,names)):Scene.Rename(t.Text,names),Project(t.At),t.Kind is "relation_symbol" or "plane_name"?relationFont:pointFont,t.Kind,t.Kind=="plane_name"?20:12,false,polygon is null?null:center=>InsidePolygon(center,polygon));
                }
                // Print a shared segment's identical dimension once; keep all
                // of its supported facts in the target CDL.
                string MeasureKey(Measure m)
                {
                    string Pos(V v)=>$"{v.X:F6},{v.Y:F6},{v.Z:F6}";
                    var a=Pos(m.From);var b=Pos(m.To);
                    return (string.CompareOrdinal(a,b)<0?a+"|"+b:b+"|"+a)+"|"+m.PrintedValue+"|"+m.Attribute.StartsWith("MeasureOfAngle");
                }
                foreach(var m in scene.Measures.DistinctBy(MeasureKey).OrderByDescending(m=>m.Attribute.StartsWith("MeasureOfAngle")?double.MaxValue:m.PrintedValue.Length/Math.Max(1,Distance(Project(m.From),Project(m.To)))))
                {
                    string value=m.PrintedValue+(m.Attribute.StartsWith("MeasureOfAngle")?"°":"");
                    var cylinder=scene.Solids.FirstOrDefault(s=>s.Type=="Cylinder"&&m.Attribute==$"HeightOfCylinder({s.Names[0]},{s.Names[1]})");
                    bool placed=false;
                    // A cylinder's drawn silhouette side is a true height
                    // segment too. Prefer it over a crowded common axis.
                    if(cylinder is not null)
                    {
                        var side=new V(Math.Cos(scene.ViewYaw)*cylinder.Parameters[0],-Math.Sin(scene.ViewYaw)*cylinder.Parameters[0],0);
                        foreach(int sign in new[]{1,-1})
                        {
                            V a=cylinder.Origin+side*sign,b=a+new V(0,0,cylinder.Parameters[1]);
                            try{PutReviewedDimension(m.Attribute,value,Project(a),Project(b));placed=true;break;}
                            catch(InvalidDataException){}
                        }
                    }
                    if(!placed)PutReviewedDimension(m.Attribute,value,Project(m.From),Project(m.To));
                }
                // Paint text last so a later leader cannot strike through an earlier label.
                foreach(var p in Placements)
                {
                    var box=new RectangleF(p.X,p.Y,p.Width,p.Height);g.FillRectangle(Brushes.White,box);
                    var f=p.Kind is "point_name" or "math_label"?pointFont:p.Kind=="dimension"?numberFont:relationFont;
                    using var brush=new SolidBrush(ink);g.DrawString(p.Text,f,brush,box.Location,StringFormat.GenericTypographic);
                }
            }
        }
        using var ms=new MemoryStream();bmp.Save(ms,ImageFormat.Png);return ms.ToArray();
    }
    private static bool InsidePolygon(PointF p,PointF[] polygon)
    {
        bool inside=false;
        for(int i=0,j=polygon.Length-1;i<polygon.Length;j=i++)
        {
            var a=polygon[i];var b=polygon[j];
            if((a.Y>p.Y)!=(b.Y>p.Y)&&p.X<(b.X-a.X)*(p.Y-a.Y)/(b.Y-a.Y)+a.X)inside=!inside;
        }
        return inside;
    }
    private RectangleF Put(string text,PointF anchor,Font font,string kind,double radius,bool point,Func<PointF,bool>? region=null)
    {
        var size=g.MeasureString(text,font,new PointF(0,0),StringFormat.GenericTypographic);size.Width+=3;size.Height+=2;
        RectangleF best=new();double bestScore=double.MaxValue;
        for(int ring=0;ring<(point?3:10);ring++)for(int step=0;step<16;step++)
        {
            double theta=(step+2)*Math.PI/8;double r=radius+ring*13;
            var box=new RectangleF((float)(anchor.X+Math.Cos(theta)*r-size.Width/2),(float)(anchor.Y+Math.Sin(theta)*r-size.Height/2),size.Width,size.Height);
            var candidateCenter=new PointF(box.X+box.Width/2,box.Y+box.Height/2);
            if(region is not null&&!region(candidateCenter))continue;
            if(point)
            {
                double own=Distance(anchor,candidateCenter);if(own>36)continue;
                var other=ProtectedRegions.Where(p=>p.Kind=="point_anchor").Select(p=>new PointF(p.X+p.Width/2,p.Y+p.Height/2)).Where(p=>Distance(p,anchor)>2).ToArray();
                if(other.Length>0&&other.Min(p=>Distance(p,candidateCenter))<own+5)continue;
            }
            if(box.Left<12||box.Top<12||box.Right>width-12||box.Bottom>height-12)continue;
            var inflated=box;inflated.Inflate(3,3);
            if(occupied.Any(x=>x.IntersectsWith(inflated)))continue;
            if(blocked.Any(x=>x.IntersectsWith(inflated)))continue;
            double hits=segments.Count(s=>SegmentHits(inflated,s.A,s.B));
            if(hits>0)continue;
            double score=ring*3+step*.01;
            if(score<bestScore){bestScore=score;best=box;}
        }
        if(bestScore==double.MaxValue)throw new InvalidDataException("No collision-free label position");
        var center=new PointF(best.X+best.Width/2,best.Y+best.Height/2);
        // A crowded projection is rejected rather than adding a label leader.
        g.FillRectangle(Brushes.White,best);using var brush=new SolidBrush(ink);g.DrawString(text,font,brush,best.Location,StringFormat.GenericTypographic);
        occupied.Add(best);Placements.Add(new(kind,text,best.X,best.Y,best.Width,best.Height));return best;
    }
    private static bool SegmentHits(RectangleF r,PointF a,PointF b)
    {
        if(Math.Max(a.X,b.X)<r.Left||Math.Min(a.X,b.X)>r.Right||Math.Max(a.Y,b.Y)<r.Top||Math.Min(a.Y,b.Y)>r.Bottom)return false;
        // Liang-Barsky segment clipping: exact intersection with the label box.
        double lo=0,hi=1,dx=b.X-a.X,dy=b.Y-a.Y;
        foreach(var (p,q) in new[]{(-dx,a.X-r.Left),(dx,r.Right-a.X),(-dy,a.Y-r.Top),(dy,r.Bottom-a.Y)})
        {if(Math.Abs(p)<1e-9){if(q<0)return false;}else{double t=q/p;if(p<0)lo=Math.Max(lo,t);else hi=Math.Min(hi,t);if(lo>hi)return false;}}
        return true;
    }
    private static PointF Unit(float x,float y){float n=MathF.Sqrt(x*x+y*y);return n<1e-6?new(1,0):new(x/n,y/n);}
    private static double Distance(PointF a,PointF b)=>Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2));
}
