using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HilbertReviewedV11;

public record V(double X,double Y,double Z);
public record Geometry(string Kind,string[] Names,double[] Parameters,Dictionary<string,V>? Points=null);
public record Quantity(string Attribute,double Value,string Source,string Role);
public record Label(string Text,float X,float Y,float Width,float Height,string Kind);

public sealed partial class Drawing:IDisposable
{
    public readonly Bitmap Bitmap=new(960,720);
    readonly Graphics g;
    readonly Font number=new("Times New Roman",22,FontStyle.Regular,GraphicsUnit.Pixel);
    readonly Font proseFont=new("Arial",24,FontStyle.Regular,GraphicsUnit.Pixel);
    readonly Font symbol=new("Times New Roman",23,FontStyle.Italic,GraphicsUnit.Pixel);
    public List<Label> Labels=new();
    public Drawing(){g=Graphics.FromImage(Bitmap);g.Clear(Color.White);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;}
    public void Line(PointF a,PointF b,bool dashed=false,float thickness=1.8f,Color? color=null)
    {using var pen=new Pen(color??Color.FromArgb(35,35,35),thickness);if(dashed)pen.DashPattern=[4,4];g.DrawLine(pen,a,b);}
    public void Path(PointF[] p,bool dashed=false){for(int i=1;i<p.Length;i++)Line(p[i-1],p[i],dashed);}
    public void Polygon(PointF[] p,Color? fill=null){if(fill is not null){using var brush=new SolidBrush(fill.Value);g.FillPolygon(brush,p);}Path(p.Concat([p[0]]).ToArray());}
    public void Ellipse(float cx,float cy,float rx,float ry,bool dashed=false,Color? fill=null)
    {var rect=new RectangleF(cx-rx,cy-ry,2*rx,2*ry);using var pen=new Pen(Color.FromArgb(35,35,35),1.8f);if(dashed)pen.DashPattern=[4,4];if(fill is not null){using var brush=new SolidBrush(fill.Value);g.FillEllipse(brush,rect);}g.DrawEllipse(pen,rect);}
    public void Arc(float cx,float cy,float rx,float ry,float start,float sweep,bool dashed=false)
    {
        using var pen=new Pen(Color.FromArgb(35,35,35),1.8f);if(dashed)pen.DashPattern=[4,4];
        // Use parametric ellipse angles consistently with the geometric endpoints.
        // The drawing API's polar-angle interpretation differs on noncircular ellipses.
        int steps=Math.Max(12,(int)Math.Ceiling(Math.Abs(sweep)/2));
        var points=Enumerable.Range(0,steps+1).Select(i=>{double t=(start+sweep*i/steps)*Math.PI/180;return new PointF(cx+rx*(float)Math.Cos(t),cy+ry*(float)Math.Sin(t));}).ToArray();
        g.DrawLines(pen,points);
    }
    public void Text(string text,PointF at,string kind="dimension")
    {
        var font=kind=="prose"?proseFont:kind=="name"?symbol:number;
        var size=g.MeasureString(text,font,int.MaxValue,StringFormat.GenericTypographic);
        var box=new RectangleF(at.X-size.Width/2,at.Y-size.Height/2,size.Width+4,size.Height+2);
        if(box.Left<8||box.Top<8||box.Right>952||box.Bottom>712)throw new InvalidDataException("Label outside image: "+text);
        if(Labels.Any(x=>box.IntersectsWith(new RectangleF(x.X-2,x.Y-2,x.Width+4,x.Height+4))))throw new InvalidDataException("Overlapping labels: "+text);
        Labels.Add(new(text,box.X,box.Y,box.Width,box.Height,kind));
    }
    public void Dim(PointF a,PointF b,double value,float offset=22,float labelFraction=.5f)
    {
        using var pen=new Pen(Color.FromArgb(45,45,45),1.25f);
        using var cap=new AdjustableArrowCap(3.5f,4.5f,true);pen.CustomStartCap=cap;pen.CustomEndCap=cap;g.DrawLine(pen,a,b);
        double len=Math.Sqrt(Math.Pow(b.X-a.X,2)+Math.Pow(b.Y-a.Y,2));
        if(len<14)throw new InvalidDataException("Dimension span too short");
        float nx=(float)(-(b.Y-a.Y)/len),ny=(float)((b.X-a.X)/len);
        Text(F(value),new(a.X+(b.X-a.X)*labelFraction+nx*offset,a.Y+(b.Y-a.Y)*labelFraction+ny*offset));
    }
    public void Right(PointF o,PointF a,PointF b)
    {
        float ax=a.X-o.X,ay=a.Y-o.Y,bx=b.X-o.X,by=b.Y-o.Y;
        float al=MathF.Sqrt(ax*ax+ay*ay),bl=MathF.Sqrt(bx*bx+by*by);ax=ax/al*13;ay=ay/al*13;bx=bx/bl*13;by=by/bl*13;
        Path([new(o.X+ax,o.Y+ay),new(o.X+ax+bx,o.Y+ay+by),new(o.X+bx,o.Y+by)]);
    }
    public void Prose(string text)
    {
        // Only preplanned, genuine givens are printed; no solver instructions.
        var words=text.Split(' ');var lines=new List<string>();string line="";
        foreach(var word in words){var next=line.Length==0?word:line+" "+word;if(g.MeasureString(next,proseFont).Width>880){lines.Add(line);line=word;}else line=next;}if(line.Length>0)lines.Add(line);
        for(int i=0;i<lines.Count;i++)Text(lines[i],new(480,32+i*31),"prose");
    }
    public byte[] Finish()
    {
        // Check the completed line drawing before painting labels. A white label
        // background must not hide an unrelated edge or a dimension arrowhead.
        bool Clear(Label label){
            var box=Rectangle.Ceiling(new RectangleF(label.X-2,label.Y-1,label.Width+4,label.Height+2));
            if(box.Left<8||box.Right>952||box.Top<8||box.Bottom>712)return false;
            for(int y=box.Top;y<box.Bottom;y++)for(int x=box.Left;x<box.Right;x++){
                var c=Bitmap.GetPixel(x,y);if(c.R<160&&c.G<160&&c.B<160)return false;
            }return true;
        }
        var shifts=(from dx in Enumerable.Range(-6,13) from dy in Enumerable.Range(-6,13) where Math.Abs(dx)+Math.Abs(dy)<=6 orderby Math.Abs(dx)+Math.Abs(dy) select (dx:dx*2,dy:dy*2)).ToArray();
        for(int i=0;i<Labels.Count;i++){
            var original=Labels[i];Label? fitted=null;
            foreach(var (dx,dy) in original.Kind=="face_dimension"?new[]{(dx:0,dy:0)}:shifts){
                var test=original with{X=original.X+dx,Y=original.Y+dy};var box=new RectangleF(test.X-2,test.Y-1,test.Width+4,test.Height+2);
                if(Clear(test)&&!Labels.Where((_,j)=>j!=i).Any(l=>box.IntersectsWith(new RectangleF(l.X-2,l.Y-1,l.Width+4,l.Height+2)))){fitted=test;break;}
            }
            if(fitted is null)throw new InvalidDataException($"Label hides a line: {original.Text} at {original.X},{original.Y}");Labels[i]=fitted;
        }
        foreach(var l in Labels){using var brush=new SolidBrush(Color.White);g.FillRectangle(brush,l.X-2,l.Y-1,l.Width+4,l.Height+2);g.DrawString(l.Text,l.Kind=="prose"?proseFont:l.Kind=="name"?symbol:number,Brushes.Black,new PointF(l.X,l.Y),StringFormat.GenericTypographic);}
        using var ms=new MemoryStream();Bitmap.Save(ms,ImageFormat.Png);return ms.ToArray();
    }
    public void Dispose(){g.Dispose();Bitmap.Dispose();number.Dispose();proseFont.Dispose();symbol.Dispose();}
    public static string F(double x)=>x.ToString("0.##",CultureInfo.InvariantCulture);
}

public sealed class Sample:IDisposable
{
    public Drawing D=new();
    public Dictionary<string,List<string>> Target=new(){{"construction_cdl",[]},{"text_cdl",[]},{"image_cdl",[]}};
    public List<Geometry> Geometry=new();public List<Quantity> Quantities=new();
    public Dictionary<string,object> RepairAudit=new();
    public string? GoalForReviewOnly;
    public string Prose="";
    public Dictionary<string,double> Parameters=new();
    public double N(string key,double fallback)=>Parameters.GetValueOrDefault(key,fallback);
    public void C(string text)=>Target["construction_cdl"].Add(text);
    public void F(string text,string section="image_cdl"){if(!Target[section].Contains(text))Target[section].Add(text);}
    public void Q(string attribute,double value,string role,PointF? a=null,PointF? b=null,float offset=22,bool inProse=false,float labelFraction=.5f)
    {var section=inProse?"text_cdl":"image_cdl";F($"Equal({attribute},{Drawing.F(value)})",section);Quantities.Add(new(attribute,value,inProse?"prose":"diagram",role));if(!inProse&&a is not null&&b is not null)D.Dim(a.Value,b.Value,value,offset,labelFraction);}
    public void Circle(string name){C($"Cocircular({name})");F($"Circle({name})");}
    public void Cylinder(string a,string b,double r,double h,string kind="Cylinder")
    {C($"Cocircular({a})");C($"Cocircular({b})");C($"Shape({a}{b},{b}{a})");F($"{kind}({a},{b})");Geometry.Add(new(kind,[a,b],[r,h]));}
    public void Dispose()=>D.Dispose();
}

public static partial class Program
{
    static readonly JsonSerializerOptions Json=new(){WriteIndented=false,PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower};
    public const string Instruction="Read only this geometry image and any prose printed inside it. Return exactly construction_cdl, text_cdl, image_cdl. Use native Hilbert predicates plus the explicitly defined project extensions (predicate version 14). Preserve given quantities as printed; do not solve, infer hidden numbers, or turn requests into conditions. Print dimensions without unit conversions. A radius runs from the centre to the rim; a diameter crosses the centre between two rim points. Height follows the axis/perpendicular; a cone slant uses BusbarOfCone, not HeightOfCone. Coordinate ticks are not arbitrary segment lengths. For a single unlabelled cylinder/cone use O,P; concentric outer/inner pipe cylinders use A,B and C,D; connected cylinders use A/B,C/D,E/F from bottom to top. Separated pieces use A/B,C/D,E/F,G/H in row-major order. A cube uses bottom ABCD and top EFGH. A square pyramid uses base ABCD in boundary order, apex P, base centre O, and M the midpoint of side BC when needed. For the equal-short-edge T solid, describe the whole nonconvex right prism: front boundary ABCDEFGH from the lower-left corner along the bottom then around the outline, back IJKLMNOP with corresponding paired vertices AI,BJ,CK,DL,EM,FN,GO,HP and planes U,V. Record the seven short-edge equality ticks and the visible short edge AH, retaining the depth condition. A general polygonal prism uses front boundary A.. and the next unused letters for its back boundary, with planes U,V respectively. Sector centre O, starting endpoint A at the rightmost point, endpoint B reached clockwise along the drawn arc; MeasureOfArc explicitly selects the retained arc. HalfCylinder(O,P), QuarterCylinder(O,P) and ThreeQuarterCylinder(O,P) directly declare retained 180-degree, 90-degree and 270-degree cylinders, respectively; never also declare Cylinder(O,P) for the same object. HalfCone(O,P) is likewise standalone without Cone(O,P). Keep existing radius, diameter, height and slant attribute names. Hemisphere(O) directly declares a half ball; do not also output Sphere(O) for the same object. RadiusOfSphere(O) and DiameterOfSphere(O) remain its radial attributes. RemovedSphereFromCube(ABCDEFGH,O) records subtraction of the spherical solid from that cube; it is never implied by mere co-occurrence. AreaOfPolygon(VERTICES) is a scalar for a closed ordered simple planar polygon of at least five distinct vertices, not prism surface area. SimilarBetweenSphere(A,B) records explicitly stated sphere similarity. Hidden canonical identifiers are conventions, not letters read from the image. All geometry/audit metadata is excluded from model input.";
    static PointF P(V v,float scale=32,float cx=340,float by=550)=>new(cx+(float)(v.X+.55*v.Y)*scale,by+(float)(-.28*v.Y-v.Z)*scale);
    static PointF Add(PointF p,float x,float y)=>new(p.X+x,p.Y+y);
    static string Hash(byte[] b)=>Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
    static void Write(string file,object value)=>File.WriteAllText(file,JsonSerializer.Serialize(value,Json),new UTF8Encoding(false));
    static void CylinderDrawing(Drawing d,float cx,float top,float radius,float height,int fraction=1,bool hiddenBottom=true,float endRatio=.25f)
    {
        float ry=radius*endRatio,bottom=top+height;
        if(fraction==1){d.Line(new(cx-radius,top),new(cx-radius,bottom));d.Line(new(cx+radius,top),new(cx+radius,bottom));d.Arc(cx,bottom,radius,ry,0,180);if(hiddenBottom)d.Arc(cx,bottom,radius,ry,180,180,true);d.Ellipse(cx,top,radius,ry,fill:Color.FromArgb(248,248,248));return;}
        if(fraction==4){
            // Put the retained quadrant behind its axis. Both perpendicular cut
            // faces are visible, instead of one degenerating into an edge.
            PointF o=new(cx,top),a=new(cx-radius*.8660254f,top-ry*.5f),b=new(cx+radius*.5f,top-ry*.8660254f);
            d.Polygon([a,o,Add(o,0,height),Add(a,0,height)],Color.FromArgb(248,248,248));
            d.Polygon([o,b,Add(b,0,height),Add(o,0,height)],Color.White);
            d.Arc(cx,top,radius,ry,210,90);d.Right(o,a,b);return;
        }
        float sweep=fraction==2?180:90;
        PointF c=new(cx,top),e0=new(cx+radius,top),e1=fraction==2?new(cx-radius,top):new(cx,top+ry);
        d.Line(e0,Add(e0,0,height));d.Line(e1,Add(e1,0,height));
        d.Arc(cx,top,radius,ry,0,sweep);d.Arc(cx,bottom,radius,ry,0,sweep);
        d.Line(c,e0);d.Line(c,e1);d.Line(new(cx,bottom),Add(e0,0,height));d.Line(new(cx,bottom),Add(e1,0,height));
        if(fraction==4)d.Line(c,new(cx,bottom));
    }
    static void Pipe(Sample s,int variant,int k,bool prose)
    {
        double outer=s.N("outer",6+k),inner=s.N("inner",new[]{3.0,4,4,6}[k]),h=s.N("height",10+k);float scale=160/(float)outer;
        float cx=440,top=210,rx=160,ri=(float)inner*scale,bottom=top+(float)h*scale;
        s.Cylinder("A","B",outer,h);s.Cylinder("C","D",inner,h);
        s.D.Line(new(cx-rx,top),new(cx-rx,bottom));s.D.Line(new(cx+rx,top),new(cx+rx,bottom));
        const float ellipse=.7f;
        s.D.Arc(cx,bottom,rx,rx*ellipse,0,180);s.D.Arc(cx,bottom,rx,rx*ellipse,180,180,true);
        s.D.Ellipse(cx,top,rx,rx*ellipse,fill:Color.FromArgb(242,242,242));s.D.Ellipse(cx,top,ri,ri*ellipse,fill:Color.White);
        s.D.Line(new(cx-ri,top),new(cx-ri,bottom),true);s.D.Line(new(cx+ri,top),new(cx+ri,bottom),true);s.D.Ellipse(cx,bottom,ri,ri*ellipse,true);
        if(variant==0){s.Q("RadiusOfCircle(A)",outer,"outer_radius",new(cx,top),new(cx-rx,top),32,labelFraction:.75f);s.Q("RadiusOfCircle(C)",inner,"inner_radius",new(cx,top),new(cx+ri,top),18);}
        else{s.Q("DiameterOfCircle(A)",2*outer,"outer_diameter",new(cx-rx,top),new(cx+rx,top),-32,labelFraction:.125f);s.Q("DiameterOfCircle(C)",2*inner,"inner_diameter",new(cx,top-ri*ellipse),new(cx,top+ri*ellipse),24,labelFraction:.5f+22/(2*ri*ellipse));}
        s.Q("HeightOfCylinder(A,B)",h,"outer_height",new(cx+rx,top),new(cx+rx,bottom),-42);
        if(prose){s.Prose="The inner and outer cylinders have equal height.";s.F("Equal(HeightOfCylinder(C,D),HeightOfCylinder(A,B))","text_cdl");}
        // Inner height is deliberately not duplicated as a numeric diagram label.
    }
    static void Cone(Sample s,int variant,int k,bool prose)
    {
        double t=s.N("t",1+k*.5),r=s.N("cone_r",3)*t,h=s.N("cone_h",4)*t,l=Math.Sqrt(r*r+h*h);float sc=(float)Math.Min(240/r,320/h),cx=460,baseY=565,rx=(float)r*sc,top=baseY-(float)h*sc;
        s.C("Cocircular(O)");s.C("Shape(OP,PO)");s.F("Cone(O,P)");s.Geometry.Add(new("Cone",["O","P"],[r,h]));
        s.D.Line(new(cx,top),new(cx-rx,baseY));s.D.Line(new(cx,top),new(cx+rx,baseY));s.D.Arc(cx,baseY,rx,rx*.20f,0,180);s.D.Arc(cx,baseY,rx,rx*.20f,180,180,true);
        s.Q("RadiusOfCircle(O)",r,"base_radius",new(cx,baseY),new(cx+rx,baseY),27,prose);
        if(prose)s.Prose=$"The base radius is {Drawing.F(r)} cm.";
        if(variant==0)s.Q("HeightOfCone(O,P)",h,"axis_height",new(cx,top),new(cx,baseY),32);
        else s.Q("BusbarOfCone(O,P)",l,"slant_height",new(cx,top),new(cx+rx,baseY),-35);
    }
    static void Pyramid(Sample s,int variant,int k,bool prose)
    {
        double t=s.N("t",1+k*.5),a=s.N("pyramid_a",6)*t,h=s.N("pyramid_h",4)*t;float scale=(float)Math.Min(276/a,240/h);
        var pts=new Dictionary<string,V>{{"A",new(0,0,0)},{"B",new(a,0,0)},{"C",new(a,a,0)},{"D",new(0,a,0)},{"P",new(a/2,a/2,h)},{"O",new(a/2,a/2,0)},{"M",new(a,a/2,0)}};
        PointF Project(string name)=>P(pts[name],scale,245,580);
        s.C("Shape(AB,BC,CD,DA)");s.C("Coplanar(U,ABCD)");
        foreach(var edge in new[]{"AB","BC","CD","DA"}){s.C($"Shape({edge},{edge[1]}P,P{edge[0]})");s.D.Line(Project(edge[..1]),Project(edge[1..]),edge is "CD" or "DA");}
        foreach(string name in new[]{"A","B","C","D"})s.D.Line(Project("P"),Project(name),name=="D");
        s.F("Square(ABCD)",prose?"text_cdl":"image_cdl");if(prose)s.Prose="The base is a square.";
        s.Q("LengthOfLine(AB)",a,"base_edge",Project("A"),Project("B"),29);
        if(variant==0){s.C("Shape(PO,OP)");s.C("Coplanar(U,ABCDO)");s.D.Line(Project("P"),Project("O"));s.D.Right(Project("O"),Project("P"),Project("B"));s.F("PerpendicularBetweenLineAndPlane(PO,U)");s.Q("HeightOfQuadrangularPyramid(ABCD,P)",h,"pyramid_height",Project("P"),Project("O"),35);}
        else{s.C("Shape(PM,MP)");s.C("Collinear(BMC)");s.D.Line(Project("P"),Project("M"));s.D.Right(Project("M"),Project("P"),Project("B"));s.F("PerpendicularBetweenLine(PM,BC)");s.Q("LengthOfLine(PM)",Math.Sqrt(h*h+a*a/4),"face_altitude",Project("P"),Project("M"),22,labelFraction:.75f);}
        s.Geometry.Add(new("SquarePyramid",["ABCD","P"],[a,h],pts));
    }
    static void ThreeCylinders(Sample s,int variant,int k)
    {
        double[] radii=[s.N("r0",4+k*.5),s.N("r1",2+k*.5),s.N("r2",5+k*.5)],heights=[s.N("h0",2+k*.5),s.N("h1",5+k*.5),s.N("h2",2+k*.5)];
        float sc=340/(float)heights.Sum(),bottom=570,cx=460;string[] names=["A","B","C","D","E","F"];
        for(int i=0;i<3;i++){
            float hp=(float)heights[i]*sc,rx=(float)radii[i]*sc,top=bottom-hp;string a=names[2*i],b=names[2*i+1];s.Cylinder(a,b,radii[i],heights[i]);s.D.CylinderOpaqueFill(cx,top,rx,hp,.32f);CylinderDrawing(s.D,cx,top,rx,hp,hiddenBottom:false,endRatio:.32f);
            // Circle sizes belong to an actual end face, including its hidden
            // back semicircle when that face is underneath the connected solid.
            float cy=i==2?top:bottom;
            if(i!=2)s.D.Arc(cx,cy,rx,rx*.32f,180,180,true);
            var from=new PointF(cx-(variant==0?0:rx),cy);var to=new PointF(cx+rx,cy);
            string attribute=$"{(variant==0?"Radius":"Diameter")}OfCircle({a})";
            double value=radii[i]*(variant==0?1:2);
            s.Q(attribute,value,"cylinder_"+i+"_"+(variant==0?"radius":"diameter"));
            s.D.FaceDimension(from,to,value,k,variant==0?.36f:.5f,variant==0);
            s.RepairAudit["circle_face_"+i]=new{attribute,cylinder_index=i,centre=new{x=cx,y=cy},radius_pixels=rx,ellipse_ratio=.32,from=new{x=from.X,y=from.Y},to=new{x=to.X,y=to.Y},end_face=i==2?"top":"bottom",style=new[]{"plain","arrows","ticks"}[k],dimension_kind=variant==0?"radius":"diameter"};
            s.Q($"HeightOfCylinder({a},{b})",heights[i],"cylinder_"+i+"_height",new(cx+rx,top),new(cx+rx,bottom),-40);bottom=top;
        }
    }
    static Dictionary<string,V> Cube(Sample s,double side,float pixels=260)
    {
        var p=new Dictionary<string,V>{{"A",new(0,0,0)},{"B",new(side,0,0)},{"C",new(side,side,0)},{"D",new(0,side,0)},{"E",new(0,0,side)},{"F",new(side,0,side)},{"G",new(side,side,side)},{"H",new(0,side,side)}};
        foreach(var face in new[]{"ABCD","EFGH","ABFE","BCGF","CDHG","DAEH"})s.C("Shape("+string.Join(',',Enumerable.Range(0,face.Length).Select(i=>$"{face[i]}{face[(i+1)%face.Length]}"))+")");
        s.F("Cube(ABCDEFGH)");s.Geometry.Add(new("Cube",["ABCDEFGH"],[side],p));
        float scale=pixels/(float)side;PointF Q(string n)=>P(p[n],scale,260,570);
        foreach(var e in new[]{"AB","BC","CD","DA","EF","FG","GH","HE","AE","BF","CG","DH"})s.D.Line(Q(e[..1]),Q(e[1..]),e is "CD" or "DA" or "DH");
        return p;
    }
    static void EmptyCube(Sample s,int variant,int k)
    {double side=s.N("side",5+k*2);float pixels=(float)s.N("pixels",k==0?260:225);var p=Cube(s,side,pixels);if(variant==0)s.Q("SideLengthOfCube(ABCDEFGH)",side,"cube_side",P(p["A"],pixels/(float)side,260,570),P(p["B"],pixels/(float)side,260,570),30);}
    static void PartialCylinder(Sample s,int variant,int k,bool prose)
    {
        double r=s.N("radius",4+k),h=s.N("height",8+k);bool pieces=k==1&&variant==1;int fraction=k==0?(variant==0?2:4):(pieces?4:1);
        int count=pieces?4:1;float rx=pieces?100:160,hp=(float)(h/r)*rx;
        for(int i=0;i<count;i++){
            string a=count==1?"O":((char)('A'+2*i)).ToString(),b=count==1?"P":((char)('B'+2*i)).ToString();
            float cx=pieces?270+(i%2)*390:400,top=pieces?160+(i/2)*300:190;
            s.Cylinder(a,b,r,h,fraction==1?"Cylinder":fraction==2?"HalfCylinder":"QuarterCylinder");CylinderDrawing(s.D,cx,top,rx,hp,fraction);
            var radiusEnd=fraction==4?new PointF(cx+rx*.5f,top-rx*.25f*.8660254f):new PointF(cx+rx,top);
            s.Q($"RadiusOfCircle({a})",r,"piece_radius",new(cx,top),radiusEnd,fraction==4?18:-28);
            var hx=fraction==4?cx:cx+rx;
            s.Q($"HeightOfCylinder({a},{b})",h,"piece_height",new(hx,top),new(hx,top+hp),fraction==4?35:-40,prose);
        }
        if(prose)s.Prose=$"The height is {Drawing.F(h)} cm.";
    }
    static void Sector(Sample s,int variant,bool prose)
    {
        double radius=s.N("radius",12);float angle=variant==0?90:270;PointF o=new(470,380),a=new(680,380),b=variant==0?new(470,590):new(470,170);
        s.C("Cocircular(O,AB)");s.C("Shape(OA,AO)");s.C("Shape(OB,BO)");s.F("Circle(O)");s.F("Arc(OAB)");s.F($"Equal(MeasureOfArc(OAB),{angle})");if(variant==1)s.F("Equal(MeasureOfAngle(AOB),90)");
        s.D.Arc(o.X,o.Y,210,210,0,angle);s.D.Line(o,a);s.D.Line(o,b);s.D.Right(o,a,b);
        s.Q("RadiusOfCircle(O)",radius,"sector_radius",o,a,25,prose);if(prose)s.Prose=$"The circle radius is {Drawing.F(radius)} cm.";
        s.Geometry.Add(new("Sector",["OAB"],[radius,angle]));
    }
    static Dictionary<string,V> Prism(Sample s,(double x,double z)[] poly,double depth,float scale,float cx,float by)
    {
        int n=poly.Length;string lower=new(Enumerable.Range(0,n).Select(i=>(char)('A'+i)).ToArray()),upper=new(Enumerable.Range(n,n).Select(i=>(char)('A'+i)).ToArray());
        var points=new Dictionary<string,V>();for(int i=0;i<n;i++){points[lower[i].ToString()]=new(poly[i].x,0,poly[i].z);points[upper[i].ToString()]=new(poly[i].x,depth,poly[i].z);}
        PointF Q(char c)=>P(points[c.ToString()],scale,cx,by);
        void Face(string vertices)=>s.C("Shape("+string.Join(',',Enumerable.Range(0,vertices.Length).Select(i=>$"{vertices[i]}{vertices[(i+1)%vertices.Length]}"))+")");
        Face(lower);Face(upper);s.C($"Coplanar(U,{lower})");s.C($"Coplanar(V,{upper})");s.F("Prism(U,V)");
        // Render opaque visible faces instead of a transparent web of hidden edges.
        // Front profiles are CCW in XZ; the viewing vector is (.55,-1,.28).
        var visible=new List<(int i,int j,double order)>();
        for(int i=0;i<n;i++){
            int j=(i+1)%n;Face($"{lower[i]}{lower[j]}{upper[j]}{upper[i]}");
            double dx=poly[j].x-poly[i].x,dz=poly[j].z-poly[i].z;
            if(dz*.55-dx*.28>1e-8)visible.Add((i,j,(poly[i].x+poly[j].x)*.55+(poly[i].z+poly[j].z)*.28));
        }
        foreach(var (i,j,_) in visible.OrderBy(x=>x.order))s.D.Polygon([Q(lower[i]),Q(lower[j]),Q(upper[j]),Q(upper[i])],Color.FromArgb(248,248,248));
        s.D.Polygon(lower.Select(Q).ToArray(),Color.White);
        s.Geometry.Add(new("PolygonPrism",[lower,upper,"U","V"],[depth],points));return points;
    }
    static void Stepped(Sample s,int variant)
    {
        (double,double)[] poly=variant==0?[(0,0),(8,0),(8,3),(3,3),(3,6),(0,6)]:[(0,0),(9,0),(9,3),(6,3),(6,6),(3,6),(3,3),(0,3)];
        double unit=s.N("short_edge",3),depth=s.N("depth",5);poly=poly.Select(p=>(p.Item1*unit/3,p.Item2*unit/3)).ToArray();
        float sc=(float)(117/unit);var pts=Prism(s,poly,depth,sc,210,570);string next=((char)('A'+poly.Length)).ToString();
        if(variant==1){RepairTPrism(s,pts,sc,unit,depth);return;}
        s.Q("LengthOfLine(AB)",(variant==0?8:9)*unit/3,"front_width",P(pts["A"],sc,210,570),P(pts["B"],sc,210,570),30);
        s.Q("HeightOfPrism(U,V)",depth,"extrusion_length",P(pts["B"],sc,210,570),P(pts[((char)('A'+poly.Length+1)).ToString()],sc,210,570),28);
    }
    static void PolygonArea(Sample s,int variant,int k)
    {
        int n=5+k;double area=s.N("area",30+10*k),depth=s.N("depth",7+k),r=Math.Sqrt(2*area/(n*Math.Sin(2*Math.PI/n)));
        var poly=Enumerable.Range(0,n).Select(i=>(r*Math.Cos(-Math.PI/2+2*Math.PI*i/n)+r,r*Math.Sin(-Math.PI/2+2*Math.PI*i/n)+r)).ToArray();
        var points=Prism(s,poly,depth,30,235,590);string face=new(Enumerable.Range(0,n).Select(i=>(char)('A'+i)).ToArray());
        s.Q($"AreaOfPolygon({face})",area,"front_polygon_area");s.D.Text($"A = {Drawing.F(area)} cm²",P(new(r,0,r),30,235,590));
        if(variant==1){string back=((char)('A'+n)).ToString();s.Q("HeightOfPrism(U,V)",depth,"extrusion_length",P(points["A"],30,235,590),P(points[back],30,235,590),28);}
    }
    static void SimilarSpheres(Sample s,int variant)
    {
        foreach(var (name,r,cx) in new[]{("A",s.N("sphere_r0",3),280f),("B",s.N("sphere_r1",6),650f)}){
            float rx=(float)(r*72/s.N("sphere_r0",3));PointF centre=new(cx,360);s.F($"Sphere({name})");s.Geometry.Add(new("Sphere",[name],[r]));s.D.Ellipse(cx,360,rx,rx);s.D.Arc(cx,360,rx,rx*.25f,0,180);s.D.Arc(cx,360,rx,rx*.25f,180,180,true);s.Q($"RadiusOfSphere({name})",r,"sphere_radius",centre,new(cx+rx,360),-(rx*.25f+20));
        }
        if(variant==0){s.Prose="The two spheres are similar.";s.F("SimilarBetweenSphere(A,B)","text_cdl");}
    }
    static void Planes(Sample s,int variant)
    {
        PointF Q(float x,float y,float z)=>new(480+(x+.6f*y)*35,490+(-.5f*y-z)*35);
        PointF o=Q(0,0,0);s.D.Polygon([Q(-5,-5,0),Q(5,-5,0),Q(5,5,0),Q(-5,5,0)],Color.FromArgb(245,245,245));
        s.D.Polygon([Q(0,-5,0),Q(0,5,0),Q(0,5,8),Q(0,-5,8)],Color.FromArgb(230,240,245));
        s.F("Plane(U)");s.F("Plane(V)");s.F("PerpendicularBetweenPlane(U,V)");s.D.Text("U",Q(-3,-2,0),"name");s.D.Text("V",Q(0,3,6),"name");
        s.Geometry.Add(new("PerpendicularPlanes",["U","V"],[90]));
        if(variant==0){
            foreach(var (end,letter) in new[]{(Q(8,0,0),"x"),(Q(0,8,0),"y"),(Q(0,0,8),"z")}){
                s.D.Line(o,end);s.D.Text(letter,letter=="z"?Add(end,-28,-25):Add(end,15,-12),"name");for(int k=1;k<=3;k++){float t=k/4f;var q=new PointF(o.X+(end.X-o.X)*t,o.Y+(end.Y-o.Y)*t);s.D.Line(Add(q,-3,-3),Add(q,3,3));var at=letter=="x"?Add(q,0,k==2?-32:28):letter=="y"&&k==3?Add(q,0,-28):Add(q,16,16);s.D.Text((k*2).ToString(),at,"axis_tick");}
            }
        }else{s.D.Line(o,Q(0,0,4));s.D.Line(o,Q(4,0,0));s.D.Right(o,Q(0,0,4),Q(4,0,0));}
    }
    static void LinePlane(Sample s,int variant)
    {
        float flip=variant==0?1:-1;PointF b=new(480,480),a=new(480,180),c=new(480+flip*180,535);
        s.D.Polygon([new(180,460),new(470,335),new(780,460),new(490,600)],Color.FromArgb(245,245,245));s.D.Line(a,b);s.D.Line(b,c);s.D.Text("A",Add(a,-20,-10),"name");s.D.Text("B",Add(b,-24*flip,15),"name");s.D.Text("C",Add(c,20*flip,5),"name");s.D.Text("U",new(280,475),"name");
        s.C("Shape(AB,BA)");s.C("Shape(BC,CB)");s.F("Plane(U)");s.F("PerpendicularBetweenLineAndPlane(AB,U)","text_cdl");s.Prose="AB is perpendicular to plane U.";s.Geometry.Add(new("LinePlane",["AB","BC","U"],[90]));
    }
    static void Cavity(Sample s,int variant)
    {
        double side=s.N("side",10),r=side/2;var pts=Cube(s,side);float sc=(float)(240/side);s.Q("SideLengthOfCube(ABCDEFGH)",side,"cube_side",inProse:true);
        s.Prose=variant==0?$"The intact cube has side length {Drawing.F(side)} cm.":$"A hemisphere is removed from the top of a cube of side {Drawing.F(side)} cm.";
        s.D.ClearLines();s.D.OpaqueCavity(side,r,variant==1);
        s.RepairAudit["cavity_render"]=new{projection_x_y=.55,projection_z_y=1.2,scale=sc,origin_x=260,origin_y=640,side,radius=r,centre=new V(r,r,side),hemisphere_removed=variant==1,renderer="parallel-ray exact cube minus sphere intersection; lower hemisphere inside cube; opaque first material hit",visible_surface_section_guides=variant==1?1:0,hidden_meridian_lines=0,hidden_cube_edges=0};
        if(variant==0)return;
        var centre=new V(r,r,side);PointF Q(V v)=>Drawing.CavityProject(v,sc);
        s.F("Hemisphere(O)");s.F("RemovedSphereFromCube(ABCDEFGH,O)","text_cdl");s.Geometry.Add(new("Hemisphere",["O"],[r],new(){{"O",centre}}));s.Q("RadiusOfSphere(O)",r,"cavity_radius",Q(centre),Q(new(side,r,side)),-26);
    }
    static void CylinderHeight(Sample s,int variant)
    {
        double r=s.N("radius",4),h=s.N("height",11);float cx=440,rx=(float)(r*340/h);s.Cylinder("O","P",r,h);CylinderDrawing(s.D,cx,195,rx,340);
        s.Q("HeightOfCylinder(O,P)",h,"axis_height",new(cx+rx,195),new(cx+rx,535),-45);
        if(variant==1)s.Q("DiameterOfCircle(O)",2*r,"base_diameter",new(cx-rx,195),new(cx+rx,195),-35);
    }
    public static void Main(string[] args)
    {
        int at=Array.IndexOf(args,"--output");if(at<0||at+1==args.Length)throw new ArgumentException("--output NEW_DIRECTORY required");string root=Path.GetFullPath(args[at+1]);if(Directory.Exists(root)&&Directory.EnumerateFileSystemEntries(root).Any())throw new IOException("Refusing nonempty output");
        foreach(string dir in new[]{"images","records","cdl","exports"})Directory.CreateDirectory(Path.Combine(root,dir));
        var plans=new List<(string family,int k,string change,string kind)>();
        void Add(string f,int count,string change,string kind){for(int k=0;k<count;k++)plans.Add((f,k,change,kind));}
        Add("hollow_pipe",4,"radius_vs_diameter","annotation_only");Add("cone",3,"height_vs_slant","annotation_only");Add("square_pyramid",2,"vertical_vs_face_altitude","annotation_only");Add("three_cylinders",3,"radii_vs_diameters","annotation_only");Add("cube",2,"dimensioned_vs_no_dimensions","visibility");Add("partial_cylinder",2,"half_vs_quarter_or_whole_vs_pieces","shape_change");Add("sector",1,"quarter_vs_three_quarter","shape_change");Add("stepped_prism",1,"L_vs_T_section","shape_change");Add("polygon_area",2,"area_only_vs_area_and_depth","visibility");Add("similar_spheres",1,"explicit_similarity_vs_no_statement","prose");Add("perpendicular_planes",1,"coordinate_ticks_vs_no_ticks","presentation");Add("line_plane",1,"left_vs_right_in_plane_ray","presentation");Add("spherical_cavity",1,"intact_cube_vs_hemisphere_subtraction","shape_change");Add("cylinder_height",1,"height_only_vs_height_and_diameter","visibility");
        if(plans.Count!=25)throw new InvalidDataException("Expected25 pairs");
        var manifest=new List<object>();int number=0;
        foreach(var (family,k,change,kind) in plans)for(int variant=0;variant<2;variant++){
            using var sample=new Sample();bool prose=k==0&&(family is "hollow_pipe" or "cone" or "square_pyramid" or "partial_cylinder" or "sector");
            switch(family){case "hollow_pipe":Pipe(sample,variant,k,prose);break;case "cone":Cone(sample,variant,k,prose);break;case "square_pyramid":Pyramid(sample,variant,k,prose);break;case "three_cylinders":ThreeCylinders(sample,variant,k);break;case "cube":EmptyCube(sample,variant,k);break;case "partial_cylinder":PartialCylinder(sample,variant,k,prose);break;case "sector":Sector(sample,variant,prose);break;case "stepped_prism":Stepped(sample,variant);break;case "polygon_area":PolygonArea(sample,variant,k);break;case "similar_spheres":SimilarSpheres(sample,variant);break;case "perpendicular_planes":Planes(sample,variant);break;case "line_plane":LinePlane(sample,variant);break;case "spherical_cavity":Cavity(sample,variant);break;case "cylinder_height":CylinderHeight(sample,variant);break;}
            if(sample.Prose.Length>0)sample.D.Prose(sample.Prose);string id=$"hr11_review_{++number:00000}",pair=$"{family}_{k:00}",ip=$"images/{id}.png",rp=$"records/{id}.json",cp=$"cdl/{id}.json";byte[] png=sample.D.Finish();File.WriteAllBytes(Path.Combine(root,ip),png);Write(Path.Combine(root,cp),sample.Target);
            var record=new{id,pair_id=pair,split="review_only",family,parameter_index=k,variant,controlled_change=change,contrast_kind=kind,has_image_text=sample.Prose.Length>0,prose=sample.Prose,image_path=ip,image_sha256=Hash(png),target_cdl=sample.Target,geometry_audit_only=sample.Geometry,quantities_audit_only=sample.Quantities,label_boxes_audit_only=sample.D.Labels,repair_audit_only=sample.RepairAudit,goal_cdl_for_review_only=sample.GoalForReviewOnly};Write(Path.Combine(root,rp),record);
            manifest.Add(new{id,pair_id=pair,split="review_only",family,parameter_index=k,variant,controlled_change=change,contrast_kind=kind,has_image_text=sample.Prose.Length>0,image_path=ip,image_sha256=Hash(png),record_path=rp,cdl_path=cp});
        }
        File.WriteAllLines(Path.Combine(root,"manifest.jsonl"),manifest.Select(x=>JsonSerializer.Serialize(x,Json)),new UTF8Encoding(false));
        Write(Path.Combine(root,"protocol.json"),new{name="v11_controlled_review50",schema_version=HilbertFull.RepairContract.SchemaVersion,count=50,pairs=25,instruction=Instruction,training_performed=false,model_predictions_present=false,manual_review_completed=false,scope="Synthetic development/review set. No Hilbert images, numerical givens or human-corrected Hilbert labels are copied into training. Annotation-only pairs keep geometry fixed; shape-change pairs explicitly do not. The T composite uses a basic cuboid and a separate review-only goal, following Hilbert annotation granularity.",native_export_policy="Never silently convert partial solids to full solids or polygon area to quadrilateral area.",render_policy=new{dimension_font_pixels=22,prose_font_pixels=24,extension_lines=false,opaque_polygonal_prisms=true,maximum_label_nudge_pixels=12,line_occlusion_checked_before_text=true,circle_dimensions_on_end_faces=true,face_dimension_label_anchor_locked=true,opaque_spherical_cavity=true},seed="Deterministic parameter-index recipes; no unrecorded RNG",application_sha256=Hash(File.ReadAllBytes(typeof(Program).Assembly.Location))});
        Console.WriteLine(JsonSerializer.Serialize(new{output=root,count=number,pairs=plans.Count,status="GENERATED_AUDIT_PENDING"},Json));
    }
}
