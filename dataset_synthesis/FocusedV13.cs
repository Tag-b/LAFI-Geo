using System.Drawing;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using R = HilbertReviewedV11;

namespace HilbertFull;

/// <summary>New synthetic scenes, never copies of the reviewed Hilbert images.</summary>
public static partial class FocusedV13
{
    public static readonly string[] Families = [
        "no_dimension_cuboid","sparse_cuboid","cone_slant_only","square_pyramid_unknown_height","external_line_cylinder",
        "edge_dimension_cylinder","oblique_chord_cylinder","sphere_diameter","triangular_prism_bindings","triangular_prism_views",
        "multi_cuboids","two_cuboids_cylinder","stepped_two_cuboids","tee_two_cuboids","roof_prisms",
        "water_pour","water_reorientation","water_two_tanks","liquid_cones","cone_total_height",
        "cone_in_cylinder","two_spheres_cylinder","cylinder_hemisphere","two_hemispheres","half_cone",
        "cuboid_cylinder_hole","three_quarter_cylinder","symbol_volume_cylinder",
        "frustum_outline","frustum_dimensions","half_cylinder_radius","half_cylinder_diameter","sphere_measure_pair","symbol_height_cylinder","named_box_diagonal","triangular_prism_altitude","coplanar_segments","cylinders_before_after","three_cylinders_radial_dimension",
        "hourglass_prism","sparse_cylinder_in_sphere",CuboidInvertedPyramidFamily
    ];
    static readonly HashSet<string> MandatoryText=["water_pour","water_reorientation","liquid_cones"];
    static readonly HashSet<string> PromoteText=["edge_dimension_cylinder","multi_cuboids","stepped_two_cuboids","cone_total_height","sphere_diameter","half_cone"];
    public const string Instruction =
        "Read only the image and prose printed in it. Return exactly construction_cdl, text_cdl, image_cdl as JSON lists. " +
        "Use native Hilbert GDL and the explicit version-14 extensions. Do not solve, invent numeric givens, copy a nearby number to a different segment, or encode a request as a fact. " +
        "text_cdl records prose givens, image_cdl diagram givens and solid geometry; construction_cdl records closed Shape boundaries and Collinear/Coplanar/Cocircular/Cospherical declarations. " +
        "A drawn unnumbered radius, altitude or edge has no numeric value. Retain every distinct solid, including partially filled regions. A radius joins centre to rim; a diameter joins two rim points through the centre. " +
        "Cone slant is BusbarOfCone, not axis height. A dimension spanning a cone and cylinder is Add(HeightOfCylinder(...),HeightOfCone(...)). Use legal arithmetic Mul(4,Sqrt(3)); L maps to scalar l. " +
        "Respect visible point letters. Virtual letters are conventions: an unlabelled cuboid uses bottom ABCD in boundary order and corresponding top EFGH; a second starts with IJKL and MNOP, reusing existing identifiers at actual shared polyhedral vertices in the same view. " +
        "For L/T composites, ABCDEFGH is the full horizontal block and IJKLMNOP the narrower block/stem. The T crossbar may be above or below its stem; preserve the depicted contact/coplanarity. " +
        "For two blocks joined by a cylinder use left ABCDEFGH, right IJKLMNOP, cylinder Q,R. Its axis is horizontal; block height is not cylinder radius. " +
        "For a roof use cuboid ABCDEFGH, roof triangular bases EFI and HGJ (I,J ridge ends); K is midpoint of EF. IsAltitudeOfTriangle(IK,IEF) and HeightOfTriangle(IEF) start at apex I. " +
        "A single cylinder uses bottom O and top P; a horizontal one has left centre O and right centre P. Visible rim letters do not denote centres. " +
        "For three aligned cylinders, keep A/B, C/D and E/F as the three cylinder endpoints. A dimension from a circular centre to one rim is RadiusOfCircle; a dimension spanning opposite rim points through the centre is DiameterOfCircle. This applies in both vertical and horizontal views; do not infer the attribute from projected visual width alone. " +
        "For an unlabelled oblique segment across a cylinder, A is its rim endpoint on the P end face and C its endpoint on the O end face. Use LengthOfLine(AC), with printed L mapped to scalar l; this segment is distinct from axis OP and the parallel side edges. " +
        "For an unlabelled cylinder inscribed in a sphere, sphere centre is O, lower cylinder base centre P and upper Q, with Collinear(POQ). A ray from sphere centre to its rim gives RadiusOfSphere(O); do not assign it to RadiusOfCircle(P/Q) or invent a cone. " +
        "An external AB crossing the projected cylinder does not alone imply a diameter or collinearity. If a base diameter is explicitly shown along AB, use its visible rim endpoints C,D and visible centre O or P: declare their ordered collinearity and IsDiameterOfCircle(CD,centre). External endpoints A,B are not diameter endpoints. " +
        "A stacked cylinder/cone uses cylinder A,B bottom to top and cone B,P. An internal cone sharing the cylinder base and top centre is Cone(A,B) with Cylinder(A,B). " +
        "A cylinder containing two balls uses cylinder A,B and spheres O,P bottom to top. Encode axis alignment, contact and height equal to the sum of diameters. " +
        "Cylinder with a hemisphere uses Cylinder(A,B) and Hemisphere(O) centred at B; equal radii describe the joint. Two opposite hemispheres use small A, large B and common centre O, plus OppositeHemispherePair(A,B). " +
        "Hemisphere(O) is a standalone half ball; never also output Sphere(O) for that object. RadiusOfSphere(O), DiameterOfSphere(O) and IsCentreOfSphere retain their existing signatures for a hemisphere. Other complete spheres keep their own Sphere declarations. HalfCone(O,P) is a standalone half cone cut through OP; never also declare Cone(O,P). " +
        "A single sphere is O. Square pyramid base ABCD, apex P, centre O. " +
        "For triangular orthographic views use base ABC and corresponding DEF, planes U,V; A/B are the left/right ends of the horizontal side in the triangular view, C its other vertex. Side-view width is the altitude from C to AB, not necessarily side AB. A plain three-view prism has no auxiliary point unless one is visibly printed. In the altitude template, a drawn altitude with a right-angle marker defines the canonical foot M even if the letter M is absent; use Collinear(AMB) and IsAltitudeOfTriangle(CM,CAB). Do not turn that right-angle mark into MeasureOfAngle(BCA) or an angle at the apex. " +
        "Water-rise diagram: A bottom centre, B original surface, C final surface, D rim. Cylinder(A,D) container, (A,B) original water, (A,C) final water, (B,C) added layer; h is AB, x is BC. Right source-liquid cuboid uses EFGHIJKL. " +
        "For paired water tanks, left liquid is ABCDEFGH and container ABCDQRST; right liquid IJKLMNOP and container IJKLUVWX. Shared bottom points are intentional. Treat these as roles/states, not four disjoint physical tanks. " +
        "For two liquid cones, outer cones A,P and C,Q have distinct apices; liquid cones B,P and D,Q share only their own container apex. Radii at liquid surfaces are B,D. " +
        "Shading alone does not imply equal volumes or a transfer. Encode volume equality only when stated in the image. Use native Hilbert scalar values without unit wrappers; keep printed units in the image only and do not add answers.";
    static readonly JsonSerializerOptions Json=new(){PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower};
    static string Hash(byte[] b)=>Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
    static void Write(string p,object x)=>File.WriteAllText(p,JsonSerializer.Serialize(x,Json),new UTF8Encoding(false));
    static string F(double x)=>x.ToString("0.##",CultureInfo.InvariantCulture);
    static PointF Add(PointF p,float x,float y)=>new(p.X+x,p.Y+y);

    sealed partial class B:IDisposable
    {
        public readonly R.Sample S=new();
        public readonly Dictionary<string,R.V> Points=[];
        public readonly Dictionary<string,PointF> Screen=[];
        public readonly List<object> Bindings=[];
        public readonly List<object> Roles=[];
        public readonly Dictionary<string,double> Variables=[];
        public readonly List<string> Prose=[];
        public bool Promote;
        public B(bool promote){Promote=promote;}
        public void P(string n,R.V p,PointF q){if(Points.TryGetValue(n,out var old)&&old!=p)throw new InvalidDataException("Conflicting point "+n);Points[n]=p;Screen[n]=q;}
        public void C(string c){if(!S.Target["construction_cdl"].Contains(c))S.C(c);}
        public void Fact(string c,string section="image_cdl")=>S.F(c,section);
        public void Face(string v)=>C("Shape("+string.Join(',',Enumerable.Range(0,v.Length).Select(i=>$"{v[i]}{v[(i+1)%v.Length]}"))+")");
        public void Name(string n,float dx=0,float dy=-20)=>S.D.Text(n,Add(Screen[n],dx,dy),"name");
        public void Numeric(string attr,double value,string role,PointF at)
        {
            if(Math.Abs(double.Parse(F(value),CultureInfo.InvariantCulture)-value)>1e-7)
                throw new InvalidDataException("Independent numeric value needs resampling");
            string section=Promote?"text_cdl":"image_cdl";Promote=false;
            if(section=="text_cdl")Prose.Add($"The {role} is {F(value)} cm.");
            else S.D.Text(F(value),at);
            Fact($"Equal({attr},{F(value)})",section);
            S.Quantities.Add(new(attr,value,section=="text_cdl"?"prose":"diagram",role));
            Bindings.Add(new{attribute=attr,value,printed=F(value),role,unit="cm",source=section=="text_cdl"?"prose":"diagram",at});
        }
        public void Symbol(string attr,string symbol,double value,string role,PointF at,string? visible=null)
        {
            Variables[symbol]=value;S.D.Text(visible??symbol,at,"name");Fact($"Equal({attr},{symbol})");
            Bindings.Add(new{attribute=attr,value,printed=visible??symbol,expression=symbol,role,unit="cm",source="diagram",at});
        }
        public void Expression(string attr,string expr,double value,string printed,string role,PointF at)
        {
            S.D.Text(printed,at);Fact($"Equal({attr},{expr})");
            Bindings.Add(new{attribute=attr,value,printed,expression=expr,role,unit="cm",source="diagram",at});
        }
        public void Box(string names,double x,double y,double z,double a,double d,double h,float cx,float by,float scale,string role,bool draw=true,bool cube=false)
        {
            double[] xs=[0,a,a,0,0,a,a,0],ys=[0,0,d,d,0,0,d,d],zs=[0,0,0,0,h,h,h,h];
            for(int i=0;i<8;i++)P(names[i].ToString(),new(x+xs[i],y+ys[i],z+zs[i]),new(cx+(float)(xs[i]+.5*ys[i])*scale,by-(float)(zs[i]+.28*ys[i])*scale));
            foreach(string f in PolyhedralTopology.BoxFaces(names))Face(f);
            string kind=cube?"Cube":"Cuboid";
            Fact($"{kind}({names})");
            S.Geometry.Add(new(kind,[names],[a,d,h],names.ToDictionary(c=>c.ToString(),c=>Points[c.ToString()])));
            Roles.Add(new{entity=$"{kind}({names})",role});
            if(draw){
                PointF[] Q(string f)=>f.Select(c=>Screen[c.ToString()]).ToArray();
                bool liquid=role.Contains("liquid",StringComparison.OrdinalIgnoreCase);
                S.D.Polygon(Q(names[4..]),Color.FromArgb(liquid?230:248,liquid?230:248,liquid?230:248));
                S.D.Polygon(Q($"{names[1]}{names[2]}{names[6]}{names[5]}"),Color.FromArgb(liquid?218:245,liquid?218:245,liquid?218:245));
                S.D.Polygon(Q($"{names[0]}{names[1]}{names[5]}{names[4]}"),liquid?Color.FromArgb(224,224,224):Color.White);
                foreach(string e in new[]{$"{names[0]}{names[3]}",$"{names[3]}{names[2]}",$"{names[3]}{names[7]}"})S.D.Line(Screen[e[..1]],Screen[e[1..]],true);
            }
        }
        public void Solid(string type,string[] names,double[] pars,string role)
        {
            Fact(type=="Sphere"?$"Sphere({names[0]})":$"{type}({string.Join(',',names)})");
            S.Geometry.Add(new(type,names,pars));
            Roles.Add(new{entity=$"{type}({string.Join(',',names)})",role});
        }
        public void Cylinder(string a,string b,double r,double h,string role,double bottom=0)
        {
            C($"Cocircular({a})");C($"Cocircular({b})");Face(a+b);
            Solid("Cylinder",[a,b],[r,h],role);
            if(!Points.ContainsKey(a))Points[a]=new(0,0,bottom);
            if(!Points.ContainsKey(b))Points[b]=new(0,0,bottom+h);
        }
        public void Cone(string a,string p,double r,double h,string role)
        {C($"Cocircular({a})");Face(a+p);Solid("Cone",[a,p],[r,h],role);}
        public void Sphere(string n,double r,R.V centre,string role)
        {C($"Cospherical({n})");C($"Cocircular({n})");Solid("Sphere",[n],[r],role);Points[n]=centre;}
        public void Hemisphere(string n,double r,R.V centre,string role)
        {C($"Cospherical({n})");C($"Cocircular({n})");Solid("Hemisphere",[n],[r],role);Points[n]=centre;}
        public void Dispose()=>S.Dispose();
    }
    static void Cyl(R.Drawing d,float cx,float top,float r,float h,bool fill=false,float endRatio=.24f)
    {
        if(fill)d.Polygon([new(cx-r,top),new(cx+r,top),new(cx+r,top+h),new(cx-r,top+h)],Color.FromArgb(224,224,224));
        d.Line(new(cx-r,top),new(cx-r,top+h));d.Line(new(cx+r,top),new(cx+r,top+h));
        d.Arc(cx,top+h,r,r*endRatio,0,180);d.Arc(cx,top+h,r,r*endRatio,180,180,true);
        d.Ellipse(cx,top,r,r*endRatio,fill:fill?Color.FromArgb(224,224,224):Color.White);
    }
    static void ConePic(R.Drawing d,float cx,float top,float r,float h,bool inverted=false,Color? fill=null,float endRatio=.24f)
    {
        float baseY=inverted?top:top+h,apexY=inverted?top+h:top;
        if(fill is not null)d.Polygon([new(cx-r,baseY),new(cx+r,baseY),new(cx,apexY)],fill);
        d.Line(new(cx-r,baseY),new(cx,apexY));d.Line(new(cx+r,baseY),new(cx,apexY));
        d.Arc(cx,baseY,r,r*endRatio,0,180);d.Arc(cx,baseY,r,r*endRatio,180,180,true);
    }
    static void Hem(R.Drawing d,float cx,float cy,float r,bool up)
    {d.Arc(cx,cy,r,r,up?180:0,180);d.Arc(cx,cy,r,r*.24f,0,180);d.Arc(cx,cy,r,r*.24f,180,180,true);}
    static void OpaqueUpperHem(R.Drawing d,float cx,float cy,float r)
    {
        var upper=Enumerable.Range(0,91).Select(i=>{double t=(180+i*2)*Math.PI/180;return new PointF(cx+r*(float)Math.Cos(t),cy+r*(float)Math.Sin(t));});
        var front=Enumerable.Range(0,91).Select(i=>{double t=i*2*Math.PI/180;return new PointF(cx+r*(float)Math.Cos(t),cy+r*.24f*(float)Math.Sin(t));});
        d.Polygon(upper.Concat(front).ToArray(),Color.White);Hem(d,cx,cy,r,true);
    }
    static void Tick(R.Drawing d,PointF a,PointF b)
    {var p=new PointF((a.X+b.X)/2,(a.Y+b.Y)/2);float dx=b.X-a.X,dy=b.Y-a.Y,l=MathF.Sqrt(dx*dx+dy*dy);d.Line(Add(p,-dy/l*6,dx/l*6),Add(p,dy/l*6,-dx/l*6));}
    static void EqualTicks(B b,string[] edges)
    {
        foreach(string edge in edges){
            Tick(b.S.D,b.Screen[edge[..1]],b.Screen[edge[1..]]);
            if(edge!="AE")b.Fact($"Equal(LengthOfLine({edge}),LengthOfLine(AE))");
        }
    }
    static void Tri(B b,string front,string back,string plane1,string plane2)
    {
        foreach(string face in PolyhedralTopology.PrismFaces(front,back))b.Face(face);
        b.C($"Coplanar({plane1},{front})");b.C($"Coplanar({plane2},{back})");
        b.Fact($"RightTriangularPrism({front},{back})");b.Fact($"Prism({plane1},{plane2})");
        b.S.Geometry.Add(new("TriangularPrism",[front,back,plane1,plane2],[],(front+back).ToDictionary(c=>c.ToString(),c=>b.Points[c.ToString()])));
    }

    static B Make(string family,int k,int seed,bool language)
    {
        if(CompletionFamilies.Contains(family))return MakeCompletion(family,k,seed,language);
        var rng=new Random(seed);double u=rng.Next(60,801)/100.0; // exact short givens; independently sampled physical scales.
        var b=new B(language&&!MandatoryText.Contains(family));var d=b.S.D;
        double N(int n)=>Math.Round(n*u,2);
        PointF P(float x,float y)=>new(x,y);
        switch(family){
        case "cuboid_cylinder_hole":Hole(b,k,u);break;
        case "three_quarter_cylinder":ThreeQuarters(b,k,u);break;
        case "symbol_volume_cylinder":SymbolVolume(b,k,u);break;
        case "no_dimension_cuboid":case "sparse_cuboid":
            int width=rng.Next(6,16),depth=rng.Next(3,9),height=rng.Next(2,10);
            b.Box("ABCDEFGH",0,0,0,N(width),N(depth),N(height),240,580,30/(float)u,"solid");
            if(family=="sparse_cuboid")b.Numeric("LengthOfLine(AB)",N(width),"front bottom edge length",P(240+width*15,615));
            break;
        case "multi_cuboids":
            b.Box("ABCDEFGH",0,0,0,N(6),N(4),N(7),100,565,35/(float)u,"left block");
            b.Box("IJKLMNOP",N(14),0,0,N(5),N(3),N(6),570,565,35/(float)u,"right block");
            b.Numeric("LengthOfLine(AE)",N(7),"left block height",P(65,440));
            b.Numeric("LengthOfLine(IM)",N(6),"right block height",P(535,450));
            if(k%2==0){b.Numeric("LengthOfLine(AB)",N(6),"left block front width",P(200,610));b.Numeric("LengthOfLine(IJ)",N(5),"right block front width",P(650,610));}
            break;
        case "stepped_prism":case "stepped_two_cuboids":case "tee_two_cuboids":
        {
            bool shortEdges=family=="stepped_prism",tee=family is "tee_two_cuboids" or "stepped_prism";
            double a=N(shortEdges?3:12),h=N(shortEdges?1:3),upW=N(shortEdges?1:4),upH=N(shortEdges?1:7),dep=N(shortEdges?rng.Next(2,5):3),offset=N(shortEdges?1:tee?4:8);
            float sc=(shortEdges?117:30)/(float)u;
            if(tee&&k%2==1){
                b.Box("IJKLMNOP",offset,0,0,upW,dep,upH,220+(float)offset*sc,595,sc,"lower stem");
                b.Box("ABCDEFGH",0,0,upH,a,dep,h,220,595-(float)upH*sc,sc,"upper horizontal crossbar");
                b.C("Coplanar(U,ABCDMNOP)");b.C("Collinear(AMNB)");b.C("Collinear(DPOC)");
                b.Fact("Equal(LengthOfLine(AM),LengthOfLine(NB))");Tick(d,b.Screen["A"],b.Screen["M"]);Tick(d,b.Screen["N"],b.Screen["B"]);
                if(shortEdges){
                    EqualTicks(b,["AE","AM","MI","IJ","JN","NB","BF"]);
                    var q=b.Screen["A"];b.Numeric("LengthOfLine(AE)",h,"marked short edge length",Add(q,-40,-(float)h*sc/2));
                    var from=b.Screen["B"];var to=b.Screen["C"];b.Numeric("LengthOfLine(BC)",dep,"extrusion depth",P((from.X+to.X)/2,(from.Y+to.Y)/2+35));break;
                }
                b.Numeric("LengthOfLine(AB)",a,"horizontal crossbar width",P(400,230));b.Numeric("LengthOfLine(AE)",h,"crossbar height",P(182,340));
                b.Numeric("LengthOfLine(IJ)",upW,"stem width",P(400,635));b.Numeric("LengthOfLine(IM)",upH,"stem height",P(430,490));
                break;
            }
            b.Box("ABCDEFGH",0,0,0,a,dep,h,220,595,sc,"lower horizontal block");
            b.Box("IJKLMNOP",offset,0,h,upW,dep,upH,220+(float)offset*sc,595-(float)h*sc,sc,"upper block");
            b.C("Coplanar(U,EFGHIJKL)");
            if(tee){b.C("Collinear(EIJF)");b.C("Collinear(HLKG)");}
            else{b.C("Collinear(EIF)");b.C("Collinear(HLG)");}
            if(shortEdges){
                EqualTicks(b,["AE","EI","IM","MN","NJ","JF","FB"]);
                var q=b.Screen["A"];b.Numeric("LengthOfLine(AE)",h,"marked short edge length",Add(q,-40,-(float)h*sc/2));
                var from=b.Screen["B"];var to=b.Screen["C"];b.Numeric("LengthOfLine(BC)",dep,"extrusion depth",P((from.X+to.X)/2,(from.Y+to.Y)/2+35));break;
            }
            b.Numeric("LengthOfLine(AB)",a,"lower block width",P(400,635));
            b.Numeric("LengthOfLine(AE)",h,"lower block height",P(182,550));
            b.Numeric("LengthOfLine(IJ)",upW,"upper block width",P(family=="tee_two_cuboids"?460:580,230));
            if(k%2==1){
                var low=b.Screen["B"];var high=b.Screen["N"];float x=high.X+90;
                d.Line(new(x,low.Y),new(x,high.Y));d.Line(new(x-8,low.Y),new(x+8,low.Y));d.Line(new(x-8,high.Y),new(x+8,high.Y));
                b.Numeric("Add(LengthOfLine(AE),LengthOfLine(IM))",h+upH,"total composite height",new(x+48,(low.Y+high.Y)/2));
            }else b.Numeric("LengthOfLine(IM)",upH,"upper block height",P(family=="tee_two_cuboids"?430:550,400));
            if(tee){b.Fact("Equal(LengthOfLine(EI),LengthOfLine(JF))");Tick(d,b.Screen["E"],b.Screen["I"]);Tick(d,b.Screen["J"],b.Screen["F"]);}
            else b.C("Collinear(BFN)");
            break;
        }
        case "two_cuboids_cylinder":ConnectedBlocks(b,k,u,language);break;
        case "edge_dimension_cylinder":
        {
            double r=N(3),h=N(12);b.Points["O"]=new(0,0,0);b.Points["P"]=new(h,0,0);
            b.Cylinder("O","P",r,h,"solid");
            foreach(var(n,p,q)in new[]{("A",new R.V(0,0,r),P(260,295)),("B",new R.V(h,0,r),P(710,295)),("C",new R.V(h,0,-r),P(710,495)),("D",new R.V(0,0,-r),P(260,495))})b.P(n,p,q);
            b.C("Cocircular(O,AD)");b.C("Cocircular(P,BC)");b.Face("ABCD");
            d.Ellipse(260,395,28,100);d.Arc(710,395,28,100,-90,180);d.Arc(710,395,28,100,90,180,true);
            foreach(string e in new[]{"AB","DC","AD","BC"})d.Line(b.Screen[e[..1]],b.Screen[e[1..]],e=="BC");
            foreach(string n in new[]{"A","B","C","D"})b.Name(n,0,n is "A" or "B"?-27:27);
            b.Numeric("LengthOfLine(AB)",h,"segment AB length",P(480,250));
            break;
        }
        case "oblique_chord_cylinder":
            ObliqueCylinderVariant(b,k,rng,language);break;
        case ThreeCylinderDimensionFamily:
            ThreeCylinderDimensionVariant(b,k,rng,language);break;
        case "external_line_cylinder":
        {
            double metricHeight=N(rng.Next(7,13)),metricRadius=N(3);float pictureHeight=(float)(metricHeight/metricRadius*110),bottom=200+pictureHeight;
            b.Cylinder("O","P",metricRadius,metricHeight,"solid");Cyl(d,480,200,110,pictureHeight);
            if(k%2==0){
                float sc=110/(float)metricRadius;var a=P(rng.Next(220,291),rng.Next(255,306));var z=P(rng.Next(720,801),rng.Next(555,611));
                b.P("A",new((a.X-480)/sc,0,(bottom-a.Y)/sc),a);b.P("B",new((z.X-480)/sc,0,(bottom-z.Y)/sc),z);b.Face("AB");
                d.Line(b.Screen["A"],b.Screen["B"],color:Color.FromArgb(170,55,55));
                b.Name("A",-15,-20);b.Name("B",18,20);
                b.Roles.Add(new{entity="AB",role="external line; no diameter or collinearity relation is given"});
            }else{
                bool top=k==3;string centre=top?"P":"O";
                double radius=metricRadius,z=top?metricHeight:0,theta=(top?-1:1)*rng.Next(20,51)*Math.PI/180;
                float cy=top?200:bottom,dx=110*(float)Math.Cos(theta),dy=110*.24f*(float)Math.Sin(theta);
                foreach(var(n,t)in new[]{("A",-2.4),("C",-1.0),("D",1.0),("B",2.4)})
                    b.P(n,new(t*radius*Math.Cos(theta),t*radius*Math.Sin(theta),z),P(480+(float)t*dx,cy+(float)t*dy));
                b.Screen[centre]=P(480,cy);
                b.C($"Cocircular({centre},CD)");b.C($"Collinear(AC{centre}DB)");b.Face("AB");
                b.Fact($"IsDiameterOfCircle(CD,{centre})");
                d.Line(b.Screen["A"],b.Screen["B"],color:Color.FromArgb(170,55,55));
                d.Line(b.Screen["C"],b.Screen["D"],thickness:2.2f);
                foreach(string n in new[]{"A","B","C","D"})d.Ellipse(b.Screen[n].X,b.Screen[n].Y,2.5f,2.5f,fill:n is "A" or "B"?Color.FromArgb(170,55,55):Color.Black);
                d.Ellipse(480,cy,3.5f,3.5f,fill:Color.Black);
                b.Name("A",-25,top?20:-20);b.Name("B",25,top?-20:20);
                b.Name("C",20,top?40:-38);b.Name("D",20,top?-36:32);b.Name(centre,0,top?-50:46);
                b.Roles.Add(new{entity="AB",role="external extension of the explicitly drawn base diameter CD",diameter="CD",centre,ordered_points=$"AC{centre}DB"});
            }
            break;
        }
        case "cone_slant_only":
            b.Points["O"]=new(0,0,0);b.Points["P"]=new(0,0,N(4));b.Cone("O","P",N(3),N(4),"solid");
            ConePic(d,480,185,190,365);d.Line(P(480,550),P(670,550));
            b.Numeric("BusbarOfCone(O,P)",N(5),"cone slant length",P(625,330));break;
        case "sphere_diameter":
        {
            double diameterRadius=rng.Next(250,15001)/100.0;
            b.Sphere("O",diameterRadius,new(0,0,0),"solid");d.Ellipse(480,390,200,200);d.Ellipse(480,390,60,200,true);
            d.Line(P(480,190),P(480,590));d.Ellipse(480,390,3,3,fill:Color.Black);
            b.Numeric("DiameterOfSphere(O)",2*diameterRadius,"sphere diameter",P(520,390));break;
        }
        case "square_pyramid_unknown_height":
        {
            double a=N(8),h=N(rng.Next(5,12));var pts=new Dictionary<string,R.V>{{"A",new(0,0,0)},{"B",new(a,0,0)},{"C",new(a,a,0)},{"D",new(0,a,0)},{"O",new(a/2,a/2,0)},{"P",new(a/2,a/2,h)}};
            foreach(var(n,p)in pts)b.P(n,p,P(220+(float)(p.X+.45*p.Y)*32/(float)u,600-(float)(p.Z+.25*p.Y)*32/(float)u));
            b.Face("ABCD");b.C("Coplanar(U,ABCDO)");b.Fact("Square(ABCD)");b.Face("PO");b.Fact("PerpendicularBetweenLineAndPlane(PO,U)");
            b.S.Geometry.Add(new("SquarePyramid",["ABCD","P"],[a,h],pts));
            foreach(string e in new[]{"AB","BC","CD","DA"}){d.Line(b.Screen[e[..1]],b.Screen[e[1..]],e is "CD" or "DA");Tick(d,b.Screen[e[..1]],b.Screen[e[1..]]);b.Face(e+"P");}
            foreach(string n in new[]{"A","B","C","D"})d.Line(b.Screen["P"],b.Screen[n],n=="D");
            d.Line(b.Screen["P"],b.Screen["O"],true);d.Right(b.Screen["O"],b.Screen["P"],b.Screen["B"]);
            b.Numeric("LengthOfLine(AB)",a,"square base edge",P(345,640));break;
        }
        case "half_cone":
        {
            double r=N(3),h=N(4);b.Cone("O","P",r,h,"half cone parent");b.Fact("HalfCone(O,P)");
            b.P("O",new(0,0,0),P(460,550));b.P("P",new(0,0,h),P(550,180));b.P("A",new(-r,0,0),P(260,550));b.P("B",new(r,0,0),P(660,550));
            b.C("Cocircular(O,AB)");b.C("Collinear(AOB)");b.Face("APB");b.Fact("IsDiameterOfCircle(AB,O)");
            d.Arc(460,550,200,85,0,180);d.Line(P(260,550),P(660,550));d.Line(P(260,550),P(550,180));d.Line(P(660,550),P(550,180));
            d.Line(P(460,550),P(550,180),true);d.Right(P(460,550),P(550,180),P(660,550));
            b.Numeric("DiameterOfCircle(O)",2*r,"base diameter",P(410,580));b.Numeric("BusbarOfCone(O,P)",N(5),"slant length",P(360,350));break;
        }
        case "cone_total_height":
        {
            double r=N(3),hc=N(7),hk=N(4);b.Cylinder("A","B",r,hc,"lower cylinder");b.Cone("B","P",r,hk,"upper cone");
            b.Points["P"]=new(0,0,hc+hk);b.C("Collinear(ABP)");
            Cyl(d,435,330,130,270);ConePic(d,435,175,130,155);
            d.Line(P(735,175),P(735,600));d.Line(P(720,175),P(750,175));d.Line(P(720,600),P(750,600));
            b.Numeric("Add(HeightOfCylinder(A,B),HeightOfCone(B,P))",hc+hk,"total height",P(790,390));break;
        }
        case "cone_in_cylinder":
        {
            double r=N(rng.Next(3,7)),h=N(rng.Next(6,13));b.Cylinder("A","B",r,h,"outer cylinder");b.Cone("A","B",r,h,"internal cone");
            float sc=(float)Math.Min(170/r,350/h),rx=(float)r*sc,hp=(float)h*sc,er=rng.Next(18,31)/100f;
            Cyl(d,480,200,rx,hp,endRatio:er);ConePic(d,480,200,rx,hp,endRatio:er);
            b.Fact("Equal(HeightOfCone(A,B),HeightOfCylinder(A,B))");
            b.Fact("Equal(DiameterOfCircle(A),DiameterOfCircle(B))");break;
        }
        case "two_spheres_cylinder":
        {
            double r=N(3);b.Cylinder("A","B",r,4*r,"container");b.Sphere("O",r,new(0,0,r),"lower ball");b.Sphere("P",r,new(0,0,3*r),"upper ball");
            b.C("Collinear(AOPB)");b.Fact("Equal(HeightOfCylinder(A,B),Add(DiameterOfSphere(O),DiameterOfSphere(P)))");
            b.Fact("Equal(DiameterOfSphere(O),DiameterOfSphere(P))");b.Fact("Equal(DiameterOfCircle(A),DiameterOfSphere(O))");
            b.Fact("Equal(LengthOfLine(OP),Add(RadiusOfSphere(O),RadiusOfSphere(P)))");b.Fact("Equal(LengthOfLine(AO),RadiusOfSphere(O))");b.Fact("Equal(LengthOfLine(PB),RadiusOfSphere(P))");
            float rp=rng.Next(80,116);int grey=rng.Next(195,231);Cyl(d,480,170,rp,4*rp);d.Ellipse(480,170+rp,rp,rp,fill:Color.FromArgb(grey,grey,grey));d.Ellipse(480,170+3*rp,rp,rp,fill:Color.FromArgb(grey,grey,grey));
            if(k%2==1)b.Numeric("DiameterOfSphere(O)",2*r,"lower sphere diameter",P(655,485));
            break;
        }
        case "cylinder_hemisphere":
        {
            double r=N(3),h=N(6);b.Cylinder("A","B",r,h,"cylinder");b.Hemisphere("O",r,new(0,0,h),"hemisphere cap");b.Fact("IsCentreOfSphere(B,O)");
            b.Fact("Equal(RadiusOfSphere(O),RadiusOfCircle(B))");Cyl(d,480,330,140,270);OpaqueUpperHem(d,480,330,140);
            b.Numeric("RadiusOfCircle(A)",r,"cylinder base radius",P(550,640));d.Line(P(480,600),P(620,600));
            b.Numeric("HeightOfCylinder(A,B)",h,"cylinder height",P(680,470));break;
        }
        case "two_hemispheres":
            b.Hemisphere("A",N(3),new(0,0,0),"small upper hemisphere");b.Hemisphere("B",N(6+k),new(0,0,0),"large lower hemisphere");
            b.Points["O"]=new(0,0,0);b.Fact("Point(O)");
            b.Fact("IsCentreOfSphere(O,A)");b.Fact("IsCentreOfSphere(O,B)");b.Fact("Hemisphere(A)");b.Fact("Hemisphere(B)");b.Fact("OppositeHemispherePair(A,B)");
            float lower=200+100*k/3f;Hem(d,480,360,lower,false);d.Ellipse(480,360,lower,lower*.24f,fill:Color.FromArgb(248,248,248));OpaqueUpperHem(d,480,360,100);
            d.Line(P(380,220),P(580,220));d.Line(P(380,210),P(380,230));d.Line(P(580,210),P(580,230));
            b.Numeric("DiameterOfSphere(A)",N(6),"small upper hemisphere diameter",P(480,185));break;
        case "triangular_prism_bindings":
        {
            double w=N(10),dep=N(12),h=N(4);float sc=25/(float)u;
            var pts=new Dictionary<string,R.V>{{"E",new(0,0,0)},{"D",new(0,dep,0)},{"A",new(0,dep,h)},{"F",new(w,0,0)},{"C",new(w,dep,0)},{"B",new(w,dep,h)},{"X",new(w/2,0,0)}};
            foreach(var(n,p)in pts)b.P(n,p,P(210+(float)(p.X+.6*p.Y)*sc,590-(float)(p.Z+.48*p.Y)*sc));
            Tri(b,"EDA","FCB","U","V");b.C("Collinear(EXF)");b.Fact("IsMidpointOfLine(X,EF)");b.Fact("Equal(LengthOfLine(EX),LengthOfLine(XF))");
            foreach(string e in new[]{"ED","DA","AE","FC","CB","BF","EF","DC","AB"})d.Line(b.Screen[e[..1]],b.Screen[e[1..]],e=="DC");
            foreach(string n in new[]{"A","B","C","D","E","F","X"})b.Name(n,n=="D"?-22:0,n is "E" or "F" or "X"?26:-23);
            d.Right(b.Screen["D"],b.Screen["A"],b.Screen["E"]);Tick(d,b.Screen["E"],b.Screen["X"]);Tick(d,b.Screen["X"],b.Screen["F"]);
            b.Fact("Equal(MeasureOfAngle(EDA),90)");
            b.Numeric("LengthOfLine(AB)",w,"segment AB length",P(550,295));b.Numeric("LengthOfLine(BC)",h,"segment BC length",P(695,395));b.Numeric("LengthOfLine(CF)",dep,"segment CF length",P(660,570));break;
        }
        case "triangular_prism_views":
        {
            double a=N(8),alt=a*Math.Sqrt(3)/2,h=N(4);
            foreach(var(n,p)in new[]{("A",new R.V(0,0,0)),("B",new R.V(a,0,0)),("C",new R.V(a/2,alt,0)),("D",new R.V(0,0,h)),("E",new R.V(a,0,h)),("F",new R.V(a/2,alt,h))})b.Points[n]=p;
            Tri(b,"ABC","DEF","U","V");b.Fact("EquilateralTriangle(ABC)");
            d.Polygon([P(130,210),P(460,210),P(460,325),P(130,325)]);d.Line(P(295,210),P(295,325));
            d.Polygon([P(570,210),P(856,210),P(856,325),P(570,325)]);
            PointF[] triangle=[P(130,390),P(460,390),P(295,630)];d.Polygon(triangle);
            for(int i=0;i<3;i++)Tick(d,triangle[i],triangle[(i+1)%3]);
            b.Numeric("HeightOfTriangularPrism(ABC,DEF)",h,"prism height",P(895,265));
            b.Expression("HeightOfTriangle(CAB)",$"Mul({F(a/2)},Sqrt(3))",alt,F(a/2)+"√3","triangle altitude (side-view width)",P(710,365));break;
        }
        case "roof_prisms":
        {
            double w=N(5),dep=N(8),h=N(6),rise=N(3);float sc=34/(float)u;
            b.Box("ABCDEFGH",0,0,0,w,dep,h,240,610,sc,"lower cuboid");
            foreach(var(n,p)in new[]{("I",new R.V(w/2,0,h+rise)),("J",new R.V(w/2,dep,h+rise)),("K",new R.V(w/2,0,h))})b.P(n,p,P(240+(float)(p.X+.5*p.Y)*sc,610-(float)(p.Z+.28*p.Y)*sc));
            Tri(b,"EFI","HGJ","U","V");b.C("Collinear(EKF)");b.Fact("IsMidpointOfLine(K,EF)");b.Fact("IsoscelesTriangle(IEF)");b.Fact("IsAltitudeOfTriangle(IK,IEF)");
            d.Polygon("EHJI".Select(c=>b.Screen[c.ToString()]).ToArray(),Color.FromArgb(245,245,245));
            d.Polygon("FGJI".Select(c=>b.Screen[c.ToString()]).ToArray(),Color.FromArgb(248,248,248));
            d.Polygon("EFI".Select(c=>b.Screen[c.ToString()]).ToArray(),Color.White);
            d.Line(b.Screen["I"],b.Screen["K"],true);d.Right(b.Screen["K"],b.Screen["I"],b.Screen["F"]);Tick(d,b.Screen["E"],b.Screen["I"]);Tick(d,b.Screen["F"],b.Screen["I"]);
            b.Numeric("LengthOfLine(AB)",w,"front width",P(320,650));b.Numeric("LengthOfLine(AE)",h,"wall height",P(195,500));b.Numeric("LengthOfLine(BC)",dep,"building depth",P(545,595));
            d.Line(P(170,304),P(170,406));d.Line(P(158,304),P(182,304));d.Line(P(158,406),P(182,406));
            b.Numeric("HeightOfTriangle(IEF)",rise,"roof triangle altitude",P(135,350));break;
        }
        case "water_pour":
        {
            double r=N(3),old=N(4),a=N(6),dep=N(5),h=N(4),rise=a*dep*h/(Math.PI*r*r),H=old+rise+N(3);
            b.Cylinder("A","D",r,H,"container");b.Cylinder("A","B",r,old,"original water");b.Cylinder("A","C",r,old+rise,"final water");b.Cylinder("B","C",r,rise,"added layer",old);
            b.Points["A"]=new(0,0,0);b.Points["B"]=new(0,0,old);b.Points["C"]=new(0,0,old+rise);b.Points["D"]=new(0,0,H);b.C("Collinear(ABCD)");
            float sc=390/(float)H,oldY=600-(float)old*sc,newY=600-(float)(old+rise)*sc;Cyl(d,250,210,90,390);
            Cyl(d,250,newY,90,600-newY,true);d.Ellipse(250,oldY,90,21.6f,true);
            d.Line(P(370,oldY),P(370,600));d.Line(P(400,newY),P(400,oldY));
            b.Symbol("HeightOfCylinder(A,B)","h",old,"original water depth",P(390,(oldY+600)/2));
            b.Symbol("HeightOfCylinder(B,C)","x",rise,"water level rise",P(425,(newY+oldY)/2));
            if(k%2==0)b.Box("EFGHIJKL",N(15),0,0,a,dep,h,550,560,30/(float)u,"source liquid region");
            else Tank(b,"EFGHIJKL","EFGHMNOP",a,dep,h+N(2),h,550,560,30/(float)u,"source");
            b.Numeric("LengthOfLine(EF)",a,"source liquid width",P(640,600));b.Numeric("LengthOfLine(FG)",dep,"source liquid depth",P(825,550));b.Numeric("LengthOfLine(EI)",h,"source liquid height",P(515,490));
            b.Prose.Add($"The cylinder radius is {F(r)} cm. All the water in the cuboid is poured into it.");
            b.Fact($"Equal(RadiusOfCircle(A),{F(r)})","text_cdl");b.Bindings.Add(new{attribute="RadiusOfCircle(A)",value=r,printed=F(r),role="container radius",unit="cm",source="prose",at=P(0,0)});
            b.Fact("Equal(VolumeOfCylinder(B,C),VolumeOfCuboid(EFGHIJKL))","text_cdl");break;
        }
        case "water_two_tanks":case "water_reorientation":WaterTanks(b,k,u,family=="water_reorientation");break;
        case "liquid_cones":
        {
            double r=N(3),H=N(12),lh=N(8);
            b.Cone("A","P",1.5*r,H,"left container");b.Cone("B","P",r,lh,"left liquid");
            b.Cone("C","Q",4*r,H/3,"right container");b.Cone("D","Q",2*r,lh/4,"right liquid");
            foreach(var(n,p)in new[]{("P",new R.V(0,0,0)),("B",new R.V(0,0,lh)),("A",new R.V(0,0,H)),("Q",new R.V(N(20),0,0)),("D",new R.V(N(20),0,lh/4)),("C",new R.V(N(20),0,H/3))})b.Points[n]=p;
            b.C("Collinear(PBA)");b.C("Collinear(QDC)");
            ConePic(d,245,200,100,360,true);ConePic(d,245,320,66.6667f,240,true,Color.FromArgb(224,224,224));d.Ellipse(245,320,66.6667f,16,fill:Color.FromArgb(224,224,224));
            ConePic(d,680,300,180,260,true);ConePic(d,680,430,90,130,true,Color.FromArgb(224,224,224));d.Ellipse(680,430,90,21.6f,fill:Color.FromArgb(224,224,224));
            d.Line(P(178.333f,320),P(245,320));d.Line(P(590,430),P(680,430));
            d.Ellipse(245,320,3,3,fill:Color.Black);d.Ellipse(680,430,3,3,fill:Color.Black);
            b.Numeric("RadiusOfCircle(B)",r,"left liquid surface radius",P(210,285));b.Numeric("RadiusOfCircle(D)",2*r,"right liquid surface radius",P(635,395));
            b.Prose.Add("The shaded liquid volumes are equal.");b.Fact("Equal(VolumeOfCone(B,P),VolumeOfCone(D,Q))","text_cdl");break;
        }
        default:throw new ArgumentException(family);
        }
        ApplyFocusedRepairs(b,family);
        if(b.Promote)throw new InvalidDataException("Prose slot has no actual given");
        if(b.Prose.Count>0)d.Prose(string.Join(' ',b.Prose));
        return b;
    }
    static void Tank(B b,string liquid,string container,double a,double dep,double H,double level,float cx,float by,float sc,string side)
    {
        b.Box(liquid,side=="left"?0:30,0,0,a,dep,level,cx,by,sc,side+" liquid",false);
        b.Box(container,side=="left"?0:30,0,0,a,dep,H,cx,by,sc,side+" container",false);
        PointF[] Q(string s)=>s.Select(c=>b.Screen[c.ToString()]).ToArray();
        b.S.D.Polygon(Q($"{liquid[0]}{liquid[1]}{liquid[5]}{liquid[4]}"),Color.FromArgb(224,224,224));
        b.S.D.Polygon(Q($"{liquid[1]}{liquid[2]}{liquid[6]}{liquid[5]}"),Color.FromArgb(224,224,224));
        b.S.D.Polygon(Q(liquid[4..]),Color.FromArgb(238,238,238));
        b.S.D.Polygon(Q(container[4..]));
        foreach(int i in Enumerable.Range(0,4))b.S.D.Line(b.Screen[container[i].ToString()],b.Screen[container[i+4].ToString()],i==3);
        foreach(int i in Enumerable.Range(0,4))b.S.D.Line(b.Screen[container[i].ToString()],b.Screen[container[(i+1)%4].ToString()],i>=2);
    }

    public static bool NeedsLanguage(string family)=>MandatoryText.Contains(family)||family=="cylinders_before_after";
    public static bool AllowsLanguage(string family)=>family is not ("no_dimension_cuboid" or "external_line_cylinder" or "cone_in_cylinder" or "sparse_cylinder_in_sphere");
    public static R.DatasetDrawing CreateForFull(string family,Random rng,bool language,bool visual,HashSet<string> excluded,int? annotationVariant=null)
    {
        int variant=annotationVariant??rng.Next(AnnotationVariantCount(family));
        if(family=="two_spheres_cylinder"&&language)variant|=1;
        using var b=Make(family,variant,rng.Next(),language);
        string baseScene=Hash(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{geometry=b.S.Geometry,points=b.Points},Json)));
        string key=Hash(Encoding.UTF8.GetBytes(family+":"+baseScene));
        if(excluded.Contains(key))throw new InvalidDataException("previous_focused_geometry");
        byte[] png=b.S.D.Finish();
        var target=RepairContract.Target(b.S.Target.ToDictionary(x=>x.Key,x=>x.Value.ToArray()));
        string prose=string.Join(' ',b.Prose);
        if((prose.Length>0)!=language)throw new InvalidDataException("Focused-language schedule mismatch");
        object payload=new{schema="focused_v15",family,source_recipe=family,annotation_variant=variant,base_scene_id=baseScene,prose,
            geometry_audit_only=b.S.Geometry,points_audit_only=b.Points,bindings_audit_only=b.Bindings,roles_audit_only=b.Roles,
            variables_audit_only=b.Variables,label_boxes_audit_only=b.S.D.Labels,dimension_spans_audit_only=b.Spans,visible_names_audit_only=b.VisibleNames,relation_evidence_audit_only=b.RelationEvidence,human_audit_status="v15_repair_instance_not_individually_reviewed"};
        object diversity=new{profile="focused_v15",parameter_set=baseScene,annotation_variant=variant,visual_policy=visual?"new physical instance; native drawing style retained":"parameterised v15 repair recipe"};
        return new(png,target,key,payload,diversity);
    }

    public static void Run(string[] args)
    {
        string Opt(string n,string fallback){int i=Array.IndexOf(args,n);return i<0?fallback:args[i+1];}
        string root=Path.GetFullPath(Opt("--output","TaskGeoCDL/reviewed_v15_samples_100_20261021"));
        if(Directory.Exists(root)&&Directory.EnumerateFileSystemEntries(root).Any())throw new IOException("Refusing nonempty output");
        int seed=int.Parse(Opt("--seed","2026102191"));
        Directory.CreateDirectory(root);foreach(string s in new[]{"images","cdl","records","exports"})Directory.CreateDirectory(Path.Combine(root,s));
        string source=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../.."));
        var hashes=Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories).Where(p=>!Path.GetRelativePath(source,p).Split(Path.DirectorySeparatorChar).Any(x=>x is "bin" or "obj" or "development"))
            .ToDictionary(p=>Path.GetRelativePath(source,p).Replace('\\','/'),p=>Hash(File.ReadAllBytes(p)));
        var dependencies=new[]{"evaluate/taskgeocdl_extended_v5/schema.py","evaluate/taskgeocdl_extended_v5/__init__.py",
            "evaluate/taskgeocdl_extended_v4/schema.py","evaluate/taskgeocdl_extended_v3/schema.py",
            "evaluate/taskgeocdl_extended_v2/schema.py","evaluate/taskgeocdl_extended/schema.py","evaluate/taskgeocdl/schema.py",
            "TaskGeoCDL/HilbertText30/AuthorReference/core/gdl/predicate_GDL.json"}.ToDictionary(p=>p,p=>Hash(File.ReadAllBytes(p)));
        Write(Path.Combine(root,"protocol.json"),new{version="reviewed_v15_repair_100",schema_version=RepairContract.SchemaVersion,seed,instruction=DatasetV15Policy.Instruction,
            source_directory=Path.GetRelativePath(Environment.CurrentDirectory,source).Replace('\\','/'),expected_count=100,expected_natural_language=30,families=ReviewFamilies,source_sha256=hashes,annotation_dependencies_sha256=dependencies,application_sha256=Hash(File.ReadAllBytes(typeof(FocusedV13).Assembly.Location)),
            review_only=true,training_performed=false,full_release_status="Repair preview; full 112-family preflight and independent audits required before release.",
            source_policy="New C# geometry; no Hilbert image, answer or corrected label is copied into training.",unit_policy="Native Hilbert scalars; one common base unit within each sample; printed units stay in images and audit metadata."});
        var images=new HashSet<string>();var geometries=new HashSet<string>();var rejects=new Dictionary<string,int>();
        using var manifest=new StreamWriter(Path.Combine(root,"manifest.jsonl"),false,new UTF8Encoding(false));
        using var parser=new StreamWriter(Path.Combine(root,"exports/review.parser.jsonl"),false,new UTF8Encoding(false));
        using var messages=new StreamWriter(Path.Combine(root,"exports/review.messages.jsonl"),false,new UTF8Encoding(false));
        int accepted=0;
        var reviewLanguage=DatasetV15Policy.ReviewLanguage(ReviewFamilies);
        for(int fi=0;fi<ReviewFamilies.Length;fi++)for(int k=0;k<4;k++){
            string family=ReviewFamilies[fi],id=$"hv15_review_{fi*4+k+1:00000}";bool language=reviewLanguage[fi*4+k];bool done=false;
            for(int attempt=0;attempt<300&&!done;attempt++){
                int sampleSeed=unchecked(seed+(fi*4+k)*1009+attempt*9719);
                try{
                    using var b=Make(family,k,sampleSeed,language);
                    byte[] png=b.S.D.Finish();string imageHash=Hash(png);
                    string baseScene=Hash(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{geometry=b.S.Geometry,points=b.Points},Json)));
                    string key=Hash(Encoding.UTF8.GetBytes(family+":"+baseScene));
                    if(!images.Add(imageHash)||!geometries.Add(key))throw new InvalidDataException("Duplicate geometry or PNG");
                    var target=RepairContract.Target(b.S.Target.ToDictionary(x=>x.Key,x=>x.Value.ToArray()));
                    string text=JsonSerializer.Serialize(target,Json),ip=$"images/{id}.png",cp=$"cdl/{id}.json",rp=$"records/{id}.json";
                    File.WriteAllBytes(Path.Combine(root,ip),png);Write(Path.Combine(root,cp),target);
                    Write(Path.Combine(root,rp),new{id,family,group="ABCDE"[fi/5].ToString(),sample_seed=sampleSeed,base_scene_id=baseScene,geometry_key=key,
                        image_path=ip,cdl_path=cp,image_sha256=imageHash,target_sha256=Hash(Encoding.UTF8.GetBytes(text)),target_cdl=target,has_image_text=language,
                        prose=string.Join(' ',b.Prose),geometry_audit_only=b.S.Geometry,points_audit_only=b.Points,bindings_audit_only=b.Bindings,roles_audit_only=b.Roles,
                        variables_audit_only=b.Variables,label_boxes_audit_only=b.S.D.Labels,model_input="image and frozen instruction only",human_audit_status="pending"});
                    manifest.WriteLine(JsonSerializer.Serialize(new{id,family,group="ABCDE"[fi/5].ToString(),has_image_text=language,image_path=ip,cdl_path=cp,record_path=rp,image_sha256=imageHash,geometry_key=key},Json));
                    parser.WriteLine(JsonSerializer.Serialize(new{id,image_path=ip,instruction=DatasetV15Policy.Instruction,target_text=text,target_cdl=target},Json));
                    messages.WriteLine(JsonSerializer.Serialize(new{id,images=new[]{ip},messages=new[]{new{role="user",content="<image>\n"+DatasetV15Policy.Instruction},new{role="assistant",content=text}}},Json));
                    done=true;accepted++;
                }catch(InvalidDataException e){rejects[e.Message]=rejects.GetValueOrDefault(e.Message)+1;}
            }
            if(!done){Write(Path.Combine(root,"generation_summary.json"),new{count=accepted,status="GENERATION_REJECTED",family,rejects});throw new InvalidDataException("Attempts exhausted for "+family);}
            if(k==3)Console.WriteLine($"Generated {accepted}/100: {family}");
        }
        Write(Path.Combine(root,"generation_summary.json"),new{count=accepted,status="GENERATED_AUDIT_PENDING",natural_language=30,family_count=25,rejects});
    }
}
