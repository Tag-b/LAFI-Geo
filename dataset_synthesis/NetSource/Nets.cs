using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HilbertNets;

public record V3(double x, double y, double z);
public record Measure(string attribute, string expression, string display);
public class Part
{
    public double rotation_degrees { get; set; }
    public string kind { get; set; } = "";
    public string names { get; set; } = "";
    public string title { get; set; } = "";
    public double radius { get; set; }
    public double height { get; set; }
    public double width { get; set; }
    public double angle_degrees { get; set; }
    public string seam { get; set; } = "";
    public double seam_fraction { get; set; } = .5;
    public Dictionary<string,V3> points { get; set; } = new();
    public List<Measure> measures { get; set; } = new();
}
public record Prose(string sentence, List<string> cdl);
public record Box(float x, float y, float width, float height);
public record InkLabel(string kind, string text, Box box, string? name, string? attribute, string? expression);
public record Anchor(string name, float x, float y);
public class Sample
{
    public string layout { get; set; } = "horizontal";
    public Dictionary<string,string> display_names { get; set; } = new();
    public double ellipse_ratio { get; set; } = .28;
    public float font_size { get; set; } = 24;
    public bool swap_inputs { get; set; }
    public string id { get; set; } = "";
    public string family { get; set; } = "";
    public string variant { get; set; } = "";
    public bool source_supported { get; set; } = true;
    public string[] reference_problem_ids { get; set; } = [];
    public List<Part> parts_for_audit_only { get; set; } = new();
    public List<Prose> prose_for_audit_only { get; set; } = new();
    public Dictionary<string,List<string>> target_cdl { get; set; } = new()
    { ["construction_cdl"] = new(), ["text_cdl"] = new(), ["image_cdl"] = new() };
    public List<InkLabel> labels_for_audit_only { get; set; } = new();
    public List<Anchor> anchors_for_audit_only { get; set; } = new();
    public int image_width { get; set; }
    public int image_height { get; set; }
}

public static class Templates
{
    public static readonly string[] Variants = ["cylinder_unfold", "rectangle_roll_ab", "rectangle_roll_bc",
        "cone_unfold", "sector_roll_cone", "cylinder_join_circumference", "cylinder_join_height"];
    static string N(double x) => x.ToString("0.########", CultureInfo.InvariantCulture);
    static Measure Num(string a, double x) => new(a,N(x),N(x));
    static Measure Pi(string a, double x) => new(a,$"Mul({N(x)},pi)",$"{N(x)}π");
    static string Eq(string a, string b) => $"Equal({a},{b})";
    static Part Solid(string kind, string names, double r, double h, string title) => new()
    { kind=kind, names=names, radius=r, height=h, title=title,
      points = new() { [names[0].ToString()] = new(0,0,0), [names[1].ToString()] = new(0,0,h) } };
    static Part Rect(string names, double w, double h, string title) => new()
    { kind="Rectangle", names=names, width=w, height=h, title=title,
      points = new() { [names[0].ToString()] = new(0,0,0), [names[1].ToString()] = new(w,0,0),
          [names[2].ToString()] = new(w,h,0), [names[3].ToString()] = new(0,h,0) } };
    static Part Sector(double r, double a, string title) => new()
    { kind="Sector", names="OAB", radius=r, angle_degrees=a, title=title,
      points = new() { ["O"]=new(0,0,0), ["A"]=new(r,0,0),
          ["B"]=new(r*Math.Cos(a*Math.PI/180),r*Math.Sin(a*Math.PI/180),0) } };
    static void Say(Sample s, string sentence, params string[] clauses) => s.prose_for_audit_only.Add(new(sentence,clauses.ToList()));

    public static Sample Make(string variant, int index, int seed)
    {
        int variantIndex=Array.IndexOf(Variants,variant);
        var random=new Random(unchecked(seed*31+index*1009+variantIndex*7919));
        double r=random.Next(100,1201)/100.0, h=random.Next(400,1601)/100.0;
        var s = new Sample { id=$"nets_{variant}_{index+1:000}", variant=variant };
        if (variant is "cylinder_unfold" or "rectangle_roll_ab" or "rectangle_roll_bc")
        {
            s.family="cylinder_rectangle"; s.reference_problem_ids=["117","499","1269"];
            bool bc=variant=="rectangle_roll_bc", unfold=variant=="cylinder_unfold";
            var cylinder=Solid("Cylinder","PQ",r,h,unfold?"Cylinder":"Rolled cylinder");
            var rectangle=Rect("ABCD",bc?h:2*Math.PI*r,bc?2*Math.PI*r:h,unfold?"Unfolded lateral surface":"Rectangle");
            if (unfold)
            {
                cylinder.measures.Add(Num("RadiusOfCircle(P)",r));
                cylinder.measures.Add(Num("HeightOfCylinder(P,Q)",h));
                s.parts_for_audit_only.AddRange([cylinder,rectangle]);
                Say(s,"The whole lateral surface of cylinder PQ is unfolded into rectangle ABCD without stretching.",
                    "Cylinder(P,Q)","Rectangle(ABCD)",Eq("LateralareaOfCylinder(P,Q)","AreaOfQuadrilateral(ABCD)"));
            }
            else
            {
                rectangle.measures.Add(bc?Num("LengthOfLine(AB)",h):Pi("LengthOfLine(AB)",2*r));
                rectangle.measures.Add(bc?Pi("LengthOfLine(BC)",2*r):Num("LengthOfLine(BC)",h));
                s.parts_for_audit_only.AddRange([rectangle,cylinder]);
                Say(s,"Rectangle ABCD is rolled without stretching or overlap to form the whole lateral surface of cylinder PQ.",
                    "Rectangle(ABCD)","Cylinder(P,Q)",Eq("LateralareaOfCylinder(P,Q)","AreaOfQuadrilateral(ABCD)"));
            }
            string circum=bc?"BC":"AB", axis=bc?"AB":"BC";
            Say(s,unfold?$"Edge {circum} corresponds to the circumference of the cylinder base.":
                $"Edges {(bc?"AB and DC":"AD and BC")} are joined; edge {circum} becomes the base rim.",
                Eq("PerimeterOfCircle(P)",$"LengthOfLine({circum})"));
            Say(s,$"Edge {axis} corresponds to the height of cylinder PQ.",Eq("HeightOfCylinder(P,Q)",$"LengthOfLine({axis})"));
        }
        else if (variant is "cone_unfold" or "sector_roll_cone")
        {
            s.family="cone_sector";s.reference_problem_ids=["369","395","406","415"];
            double angle=new[]{90,120,150,180,210,240,270,300}[random.Next(8)], slant=3*random.Next(2,41), cr=slant*angle/360, ch=Math.Sqrt(slant*slant-cr*cr);
            if(SimpleNumbers.Enabled)
            {
                // Angles above are multiples of 30 degrees. A slant in
                // multiples of 0.12 keeps the base radius at two decimals,
                // while expanding beyond the old 312 possible geometries.
                slant=.12*random.Next(50,1001);cr=slant*angle/360;ch=Math.Sqrt(slant*slant-cr*cr);
            }
            bool unfold=variant=="cone_unfold";
            var cone=Solid("Cone","PQ",cr,ch,unfold?"Cone":"Rolled cone");
            var sector=Sector(slant,angle,unfold?"Unfolded lateral surface":"Sector");
            if(unfold)
            {
                cone.measures.Add(Num("RadiusOfCircle(P)",cr));cone.measures.Add(Num("BusbarOfCone(P,Q)",slant));
                s.parts_for_audit_only.AddRange([cone,sector]);
                Say(s,"The whole lateral surface of cone PQ is unfolded into sector OAB without stretching.",
                    "Cone(P,Q)",Eq("LateralareaOfCone(P,Q)","AreaOfSector(OAB)"));
            }
            else
            {
                sector.measures.Add(Num("RadiusOfCircle(O)",slant));
                sector.measures.Add(new("MeasureOfArc(OAB)",N(angle),N(angle)+"°"));
                s.parts_for_audit_only.AddRange([sector,cone]);
                Say(s,"The whole sector OAB is rolled without stretching or overlap to form the lateral surface of cone PQ.",
                    "Cone(P,Q)",Eq("LateralareaOfCone(P,Q)","AreaOfSector(OAB)"));
            }
            Say(s,unfold?"The radial edges OA and OB correspond to the cut generator; their length is the slant height of cone PQ.":
                "The radial edges OA and OB are joined; their length becomes the slant height of cone PQ.",
                Eq("BusbarOfCone(P,Q)","RadiusOfCircle(O)"));
            Say(s,"The marked arc from A to B counterclockwise around O corresponds to the base rim of the cone.",
                Eq("PerimeterOfCircle(P)","LengthOfArc(OAB)"));
        }
        else if(variant is "cylinder_join_circumference" or "cylinder_join_height")
        {
            bool height=variant=="cylinder_join_height";
            s.family="cylinder_sheet_join";s.source_supported=!height;s.reference_problem_ids=height?[]:["359","368","1237"];
            double r2=height?r:random.Next(100,1201)/100.0, h2=height?random.Next(400,1601)/100.0:h;
            var a=Solid("Cylinder","AB",r,h,"First cylinder");
            var c=Solid("Cylinder","CD",r2,h2,"Second cylinder");
            a.measures.AddRange([Num("RadiusOfCircle(A)",r),Num("HeightOfCylinder(A,B)",h)]);
            c.measures.AddRange([Num("RadiusOfCircle(C)",r2),Num("HeightOfCylinder(C,D)",h2)]);
            var m=Solid("Cylinder","MN",height?r:r+r2,height?h+h2:h,"Rolled cylinder");
            var rect=Rect("IJKL",2*Math.PI*m.radius,m.height,"Joined lateral sheets");
            rect.seam=height?"horizontal":"vertical";rect.seam_fraction=height?(double)h/(h+h2):(double)r/(r+r2);
            s.parts_for_audit_only.AddRange([a,c,rect,m]);
            Say(s,"The whole lateral surfaces of cylinders AB and CD are cut along generators and laid flat without stretching.",
                "Cylinder(A,B)","Cylinder(C,D)");
            Say(s,height?"The sheets have equal widths and are joined in the height direction to form rectangle IJKL.":
                "The sheets have equal heights and are joined side by side to form rectangle IJKL.",
                "Rectangle(IJKL)",height?Eq("PerimeterOfCircle(A)","PerimeterOfCircle(C)"):
                    Eq("HeightOfCylinder(A,B)","HeightOfCylinder(C,D)"));
            Say(s,"Rectangle IJKL is rolled without overlap into cylinder MN; edge IJ becomes its base rim and JK its height.",
                "Cylinder(M,N)",Eq("PerimeterOfCircle(M)","LengthOfLine(IJ)"),Eq("HeightOfCylinder(M,N)","LengthOfLine(JK)"));
            Say(s,height?"The new height is the sum of the original heights; the base circumference is unchanged.":
                "The new base circumference is the sum of the original circumferences; the height is unchanged.",
                height?Eq("HeightOfCylinder(M,N)","Add(HeightOfCylinder(A,B),HeightOfCylinder(C,D))"):
                    Eq("PerimeterOfCircle(M)","Add(PerimeterOfCircle(A),PerimeterOfCircle(C))"),
                height?Eq("PerimeterOfCircle(M)","PerimeterOfCircle(A)"):
                    Eq("HeightOfCylinder(M,N)","HeightOfCylinder(A,B)"));
            Say(s,"All the original lateral area is preserved in the new cylinder.",
                Eq("LateralareaOfCylinder(M,N)","Add(LateralareaOfCylinder(A,B),LateralareaOfCylinder(C,D))"));
        }
        else throw new ArgumentException(variant);
        foreach(var part in s.parts_for_audit_only) AddGeometry(s,part);
        foreach(var prose in s.prose_for_audit_only) s.target_cdl["text_cdl"].AddRange(prose.cdl);
        return s;
    }
    static void AddGeometry(Sample s, Part p)
    {
        var c=s.target_cdl["construction_cdl"];var i=s.target_cdl["image_cdl"];string n=p.names;
        if(p.kind is "Cylinder" or "Cone")
        {
            c.Add($"Shape({n},{n[1]}{n[0]})"); c.Add($"Cocircular({n[0]})");
            i.Add($"{p.kind}({n[0]},{n[1]})");i.Add($"IsCentreOfCircle({n[0]},{n[0]})");
            if(p.kind=="Cylinder") { c.Add($"Cocircular({n[1]})");i.Add($"IsCentreOfCircle({n[1]},{n[1]})"); }
        }
        else if(p.kind=="Rectangle")
        {
            c.Add($"Shape({n[..2]},{n.Substring(1,2)},{n.Substring(2,2)},{n[3]}{n[0]})");i.Add($"Rectangle({n})");
        }
        else
        {
            c.Add($"Shape({n[0]}{n[1]},{n[1]}{n[0]})");c.Add($"Shape({n[0]}{n[2]},{n[2]}{n[0]})");
            c.Add($"Cocircular({n[0]},{n[1]}{n[2]})");i.Add($"Circle({n[0]})");i.Add($"Arc({n})");i.Add($"IsCentreOfCircle({n[0]},{n[0]})");
        }
        foreach(var m in p.measures) i.Add(Eq(m.attribute,m.expression));
    }
}

public sealed class Renderer : IDisposable
{
    readonly Bitmap bitmap;
    readonly Graphics g;
    readonly Sample sample;
    readonly Font proseFont, titleFont, labelFont, measureFont;
    readonly Pen ink=new(Color.FromArgb(40,43,47),2.4f), hidden=new(Color.FromArgb(105,109,114),1.6f){DashStyle=DashStyle.Dash}, blue=new(Color.FromArgb(62,99,133),3);
    readonly Brush inkBrush=new SolidBrush(Color.FromArgb(30,34,38));
    public Renderer(Sample s)
    {
        sample=s;
        proseFont=new("Arial",s.font_size);titleFont=new("Arial",18);labelFont=new("Times New Roman",24,FontStyle.Italic);measureFont=new("Arial",22);
        s.image_width=s.layout=="vertical"?1120:s.family=="cylinder_sheet_join"?1560:1280;
        s.image_height=s.layout=="vertical"?1480:s.family=="cylinder_sheet_join"?1120:980;
        bitmap=new(s.image_width,s.image_height);g=Graphics.FromImage(bitmap);
        g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;g.Clear(Color.White);
    }
    void Text(string text,float x,float y,Font font,string kind,string? name=null,Measure? measure=null)
    {
        text=Display(text);
        var size=g.MeasureString(text,font,10000,StringFormat.GenericTypographic);
        var b=new RectangleF(x-2,y-1,size.Width+4,size.Height+2);
        g.FillRectangle(Brushes.White,b);g.DrawString(text,font,inkBrush,new PointF(x,y),StringFormat.GenericTypographic);
        sample.labels_for_audit_only.Add(new(kind,text,new(b.X,b.Y,b.Width,b.Height),name,measure?.attribute,measure?.expression));
    }
    string Display(string text)=>System.Text.RegularExpressions.Regex.Replace(text,@"\b[A-Z]+\b",m=>string.Concat(m.Value.Select(c=>sample.display_names.GetValueOrDefault(c.ToString(),c.ToString()))));
    void PointName(string name,PointF p,float dx,float dy)
    {
        if(dx<0)dx=Math.Min(dx,-g.MeasureString(Display(name),labelFont,10000,StringFormat.GenericTypographic).Width-10);
        g.FillEllipse(inkBrush,p.X-2.8f,p.Y-2.8f,5.6f,5.6f);
        sample.anchors_for_audit_only.Add(new(name,p.X,p.Y));
        Text(name,p.X+dx,p.Y+dy,labelFont,"point",name);
    }
    void MeasureText(Measure m,float x,float y) => Text(m.display,x,y,measureFont,"measure",measure:m);
    void Line(PointF a,PointF b,Pen? p=null)=>g.DrawLine(p??ink,a,b);
    static PointF F(double x,double y)=>new((float)x,(float)y);
    void Arrow(float x1,float x2,float y)
    {
        g.DrawLine(blue,x1,y,x2,y);g.DrawLines(blue,[F(x2-14,y-9),F(x2,y),F(x2-14,y+9)]);
    }
    float Prose()
    {
        float y=22,lineHeight=(float)Math.Ceiling(g.MeasureString("Ag",proseFont).Height)+8;
        foreach(var p in sample.prose_for_audit_only)
        {
            string line="";
            foreach(string word in p.sentence.Split(' '))
            {
                string next=line.Length==0?word:line+" "+word;
                if(g.MeasureString(Display(next),proseFont).Width>sample.image_width-72)
                { Text(line,34,y,proseFont,"prose");y+=lineHeight;line=word; }
                else line=next;
            }
            Text(line,34,y,proseFont,"prose");y+=lineHeight+5;
        }
        return y+35;
    }
    void CylinderOrCone(Part p,RectangleF box)
    {
        double r=p.radius,h=p.height,ky=sample.ellipse_ratio,kz=Math.Sqrt(1-ky*ky);
        double scale=Math.Min((box.Width-110)/(2*r),(box.Height-110)/(h*kz+2*r*ky));
        double cx=box.X+box.Width/2,cy=box.Y+box.Height/2+(h*kz/2)*scale;
        PointF Project(double x,double y,double z)=>F(cx+x*scale,cy+(ky*y-kz*z)*scale);
        PointF bottom=Project(0,0,0),top=Project(0,0,h);
        var ellipse=new RectangleF((float)(cx-r*scale),(float)(cy-r*ky*scale),(float)(2*r*scale),(float)(2*r*ky*scale));
        g.DrawArc(hidden,ellipse,180,180);g.DrawArc(ink,ellipse,0,180);
        if(p.kind=="Cylinder")
        {
            var topEllipse=ellipse;topEllipse.Y=top.Y-ellipse.Height/2;g.DrawEllipse(ink,topEllipse);
            Line(Project(-r,0,0),Project(-r,0,h));Line(Project(r,0,0),Project(r,0,h));
        }
        else
        {
            double y=-r*r*ky/(h*kz),x=Math.Sqrt(r*r-y*y);
            Line(Project(-x,y,0),top);Line(Project(x,y,0),top);
        }
        Line(bottom,top,hidden);
        foreach(var m in p.measures)
        {
            if(m.attribute.StartsWith("Radius"))
            { Line(bottom,Project(r,0,0));MeasureText(m,(float)(cx+r*scale*.4),bottom.Y+27); }
            else if(m.attribute.StartsWith("Height"))
            {
                float x=(float)(cx+r*scale+32);Line(F(x,bottom.Y),F(x,top.Y));
                Line(F(x-6,bottom.Y),F(x+6,bottom.Y));Line(F(x-6,top.Y),F(x+6,top.Y));
                MeasureText(m,x+10,(bottom.Y+top.Y)/2-15);
            }
            else
            {
                double y=-r*r*ky/(h*kz),x=Math.Sqrt(r*r-y*y);var rim=Project(x,y,0);
                MeasureText(m,(rim.X+top.X)/2+24,(rim.Y+top.Y)/2-10);
            }
        }
        float nameWidth=g.MeasureString(Display(p.names[0].ToString()),labelFont,10000,StringFormat.GenericTypographic).Width;
        PointName(p.names[0].ToString(),bottom,-nameWidth-14,-34);
        nameWidth=g.MeasureString(Display(p.names[1].ToString()),labelFont,10000,StringFormat.GenericTypographic).Width;
        PointName(p.names[1].ToString(),top,-nameWidth-14,-40);
    }
    void Rectangle(Part p,RectangleF box)
    {
        float scale=(float)Math.Min((box.Width-120)/p.width,(box.Height-120)/p.height);
        float w=(float)p.width*scale,h=(float)p.height*scale,x=box.X+(box.Width-w)/2,y=box.Y+(box.Height-h)/2;
        PointF[] a=[F(x,y+h),F(x+w,y+h),F(x+w,y),F(x,y)];g.DrawPolygon(ink,a);
        if(p.seam=="vertical")Line(F(x+w*p.seam_fraction,y),F(x+w*p.seam_fraction,y+h),hidden);
        if(p.seam=="horizontal")Line(F(x,y+h*(1-p.seam_fraction)),F(x+w,y+h*(1-p.seam_fraction)),hidden);
        float mark=Math.Min(12,Math.Min(w,h)/6);
        g.DrawLines(ink,[F(x+w-mark,y+h),F(x+w-mark,y+h-mark),F(x+w,y+h-mark)]);
        foreach(var m in p.measures)
        {
            if(m.attribute.Contains(p.names[..2]))MeasureText(m,x+w/2-22,y+h+29);
            else MeasureText(m,x+w+26,y+h/2-14);
        }
        PointName(p.names[0].ToString(),a[0],-31,8);PointName(p.names[1].ToString(),a[1],9,8);
        PointName(p.names[2].ToString(),a[2],10,-38);PointName(p.names[3].ToString(),a[3],-31,-38);
    }
    void Sector(Part p,RectangleF box)
    {
        var coords=new List<PointF>{F(0,0)};
        for(int k=0;k<=180;k++) { double t=p.angle_degrees*Math.PI/180*k/180;coords.Add(F(p.radius*Math.Cos(t),p.radius*Math.Sin(t))); }
        double minX=coords.Min(q=>q.X),maxX=coords.Max(q=>q.X),minY=coords.Min(q=>q.Y),maxY=coords.Max(q=>q.Y);
        double scale=Math.Min((box.Width-130)/(maxX-minX),(box.Height-120)/(maxY-minY));
        double ox=box.X+(box.Width-(maxX-minX)*scale)/2-minX*scale;
        double oy=box.Y+(box.Height-(maxY-minY)*scale)/2+maxY*scale;
        PointF Project(double x,double y)=>F(ox+x*scale,oy-y*scale);
        var center=Project(0,0);var first=Project(p.radius,0);var last=p.points[p.names[2].ToString()];var end=Project(last.x,last.y);
        var arc=coords.Skip(1).Select(q=>Project(q.X,q.Y)).ToArray();g.DrawLines(ink,arc);
        Line(center,first);Line(center,end);
        // Direction arrow follows the marked counterclockwise arc, including major arcs.
        int mid=90;var tip=arc[mid+1];var prev=arc[mid-1];double dx=tip.X-prev.X,dy=tip.Y-prev.Y,len=Math.Sqrt(dx*dx+dy*dy);
        g.DrawLines(ink,[F(tip.X-dx/len*13+dy/len*6,tip.Y-dy/len*13-dx/len*6),tip,
            F(tip.X-dx/len*13-dy/len*6,tip.Y-dy/len*13+dx/len*6)]);
        foreach(var m in p.measures)
        {
            if(m.attribute.StartsWith("Radius"))MeasureText(m,(center.X+first.X)/2-8,center.Y+25);
            else
            {
                double t=p.angle_degrees*Math.PI/360;var pos=Project(.42*p.radius*Math.Cos(t),.42*p.radius*Math.Sin(t));
                MeasureText(m,pos.X-24,pos.Y-16);
            }
        }
        PointName(p.names[0].ToString(),center,-33,8);PointName(p.names[1].ToString(),first,9,8);
        double angle=p.angle_degrees*Math.PI/180;
        float nameWidth=g.MeasureString(p.names[2].ToString(),labelFont,10000,StringFormat.GenericTypographic).Width;
        PointName(p.names[2].ToString(),end,Math.Cos(angle)<-.15?-nameWidth-14:14,Math.Sin(angle)>.15?-52:12);
    }
    void DrawPart(Part p,RectangleF box)
    {
        Text(p.title,box.X+20,box.Y-40,titleFont,"panel");
        if(p.kind is "Cylinder" or "Cone")CylinderOrCone(p,box);else if(p.kind=="Rectangle")Rectangle(p,box);else Sector(p,box);
    }
    private void Paint()
    {
        float y=Prose();float bottom=sample.image_height-100;
        if(sample.layout=="vertical"&&sample.parts_for_audit_only.Count==2)
        {
            float h=(bottom-y-70)/2;
            DrawPart(sample.parts_for_audit_only[0],new(190,y,740,h));
            DrawPart(sample.parts_for_audit_only[1],new(190,y+h+100,740,h-30));
            g.DrawLine(blue,560,y+h+10,560,y+h+55);g.DrawLines(blue,[F(550,y+h+43),F(560,y+h+55),F(570,y+h+43)]);
        }
        else if(sample.parts_for_audit_only.Count==2)
        {
            float h=bottom-y;
            DrawPart(sample.parts_for_audit_only[0],new(40,y,530,h));
            DrawPart(sample.parts_for_audit_only[1],new(710,y,530,h));
            Arrow(601,672,y+h/2);
        }
        else
        {
            float h=bottom-y;
            DrawPart(sample.parts_for_audit_only[sample.swap_inputs?1:0],new(20,y,390,h/2-10));
            DrawPart(sample.parts_for_audit_only[sample.swap_inputs?0:1],new(20,y+h/2+35,390,h/2-35));
            DrawPart(sample.parts_for_audit_only[2],new(540,y,420,h));
            DrawPart(sample.parts_for_audit_only[3],new(1100,y,420,h));
            Arrow(440,500,y+h/2);Arrow(990,1060,y+h/2);
        }
        Text("Panels may use different drawing scales. Dashed sheet lines mark joins.",34,sample.image_height-51,titleFont,"note");
    }
    public byte[] RenderPng(){Paint();ValidateLayout();using var stream=new MemoryStream();bitmap.Save(stream,ImageFormat.Png);return stream.ToArray();}
    void ValidateLayout()
    {
        var labels=sample.labels_for_audit_only;
        for(int i=0;i<labels.Count;i++)
        {
            var a=labels[i].box;var box=new RectangleF(a.x,a.y,a.width,a.height);
            if(a.x<5||a.y<5||a.x+a.width>sample.image_width-5||a.y+a.height>sample.image_height-5)throw new InvalidDataException("Process label clipping");
            for(int j=i+1;j<labels.Count;j++){var b=labels[j].box;if(box.IntersectsWith(new RectangleF(b.x,b.y,b.width,b.height)))throw new InvalidDataException("Process label overlap");}
            foreach(var anchor in sample.anchors_for_audit_only)if(new RectangleF(a.x-3,a.y-3,a.width+6,a.height+6).Contains(anchor.x,anchor.y))throw new InvalidDataException("Process label covers point");
        }
    }
    public void Save(string path)=>File.WriteAllBytes(path,RenderPng());
    public void Dispose() { g.Dispose();bitmap.Dispose();proseFont.Dispose();titleFont.Dispose();labelFont.Dispose();measureFont.Dispose();ink.Dispose();hidden.Dispose();blue.Dispose();inkBrush.Dispose(); }
}

public static class Program
{
    public static readonly JsonSerializerOptions Json=new(){WriteIndented=true};
    public static readonly JsonSerializerOptions Compact=new();
    public const string Instruction="Parse the supplied image, including its printed prose, into a JSON object with construction_cdl, text_cdl, and image_cdl in Hilbert CDL. Put prose-given conditions and stated unfolding/rolling correspondences in text_cdl, and visible diagram conditions and numeric labels in image_cdl. Use the letters shown in each panel; different panels have independent drawing scales. Arc OAB is the marked arc from A to B counterclockwise about O, which may exceed 180 degrees. Use exact pi expressions. Do not solve for or add unstated dimensions, answers, or goals.";
    public static string Hash(string p)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))).ToLowerInvariant();
    public static void Write(string p,object value)=>File.WriteAllText(p,JsonSerializer.Serialize(value,Json),new UTF8Encoding(false));
    public static void Main(string[] args)
    {
        string Get(string k,string d) { int n=Array.IndexOf(args,k);return n>=0?args[n+1]:d; }
        string output=Path.GetFullPath(Get("--output","TaskGeoCDL/hilbert_nets_preview_v1"));
        int count=int.Parse(Get("--per-variant","2")),seed=int.Parse(Get("--seed","20261016"));
        if(count<1||count>16)throw new ArgumentException("Preview per-variant must be 1..16");
        if(Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())throw new IOException("Refusing nonempty output directory: "+output);
        Directory.CreateDirectory(output);foreach(var d in new[]{"images","cdl","records","exports"})Directory.CreateDirectory(Path.Combine(output,d));
        var rows=new List<object>();var parser=new List<string>();var messages=new List<string>();
        foreach(string variant in Templates.Variants) for(int j=0;j<count;j++)
        {
            var s=Templates.Make(variant,j,seed);string image=$"images/{s.id}.png",cdl=$"cdl/{s.id}.json",record=$"records/{s.id}.json";
            using(var renderer=new Renderer(s))renderer.Save(Path.Combine(output,image));
            Write(Path.Combine(output,cdl),s.target_cdl);Write(Path.Combine(output,record),s);
            rows.Add(new {s.id,s.family,s.variant,image_path=image,cdl_path=cdl,record_path=record,image_sha256=Hash(Path.Combine(output,image)),cdl_sha256=Hash(Path.Combine(output,cdl)),record_sha256=Hash(Path.Combine(output,record))});
            string target=JsonSerializer.Serialize(s.target_cdl,Compact);
            parser.Add(JsonSerializer.Serialize(new {s.id,image_path=image,instruction=Instruction,target_text=target,target_cdl=s.target_cdl},Compact));
            messages.Add(JsonSerializer.Serialize(new {s.id,images=new[]{image},messages=new[]{new{role="user",content=Instruction},new{role="assistant",content=target}}},Compact));
            Console.WriteLine(s.id);
        }
        File.WriteAllLines(Path.Combine(output,"manifest.jsonl"),rows.Select(v=>JsonSerializer.Serialize(v,Compact)),new UTF8Encoding(false));
        File.WriteAllLines(Path.Combine(output,"exports/samples.parser.jsonl"),parser,new UTF8Encoding(false));
        File.WriteAllLines(Path.Combine(output,"exports/samples.messages.jsonl"),messages,new UTF8Encoding(false));
        Write(Path.Combine(output,"protocol.json"),new { version="hilbert-nets-csharp-preview-v1",seed,per_variant=count,count=rows.Count,
            purpose="Preview only; not merged into the formal 6000 samples.",instruction=Instruction,variants=Templates.Variants,
            image_generator="C# System.Drawing",application_sha256=Hash(typeof(Program).Assembly.Location),
            target_scope="Hilbert three-field syntax and supported GDL signatures; parsing is not symbolic solving certification.",
            arc_convention="OAB: counterclockwise marked arc; major arcs use MeasureOfArc, not MeasureOfAngle.",
            height_join="Additional supported variant; not claimed found among the cited local source examples." });
        Console.WriteLine($"Generated {rows.Count} samples in {output}");
    }
}
