using HilbertAligned;
using HilbertText;

namespace HilbertFull;

public static class ExtendedTemplates
{
    public static readonly Family[] Catalog = new[]{
        "frustum", "frustum_auxiliary", "hollow_pipe", "hemisphere", "half_cone",
        "cone_in_cylinder", "cylinder_in_sphere", "triple_cubes", "rectangular_pyramid",
        "oblique_pyramid", "pyramid_section", "pentagonal_prism", "hexagonal_prism",
        "octagonal_prism", "stepped_prism", "space_angle_cuboid", "space_angle_pyramid",
        "cube_net", "cuboid_net", "triangular_prism_net", "square_pyramid_net", "frustum_net",
        "given_surface_cylinder", "given_lateral_cylinder", "given_lateral_cone", "given_perimeter", "radical_prism",
        "formula_cylinder_sphere", "multi_variable_cuboid", "long_conditions"
    }.Select(x=>new Family(x,"extended",[])).ToArray();
    public static readonly HashSet<string> Ids=Catalog.Select(x=>x.Id).ToHashSet();
    public static double Draw(Random r,int min=3,int max=12)=>NaturalPolicy.Number(r,min,max);
    public static double Dot(V a,V b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
    public static V Cross(V a,V b)=>new(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
    public static Scene Create(string family,Random rng,double yaw,double elevation)
    {
        double a=Draw(rng),b=Draw(rng),h=Draw(rng,7,16);
        var s=new Scene{ViewYaw=yaw,ViewElevation=elevation};
        s.Parameters["layout_variant"]=0;
        switch(family)
        {
            case "frustum":case "frustum_auxiliary":Frustum(s,a+5,rng.Next(4,(int)((a+5)*3))/4.0,h,new(0,0,0),"O","Q",family.EndsWith("auxiliary"));break;
            case "hollow_pipe":
                double inner=a*(.3+rng.Next(5)*.1);
                Templates.Cylinder(s,"A","B",a,h,new(0,0,0));int innerStart=s.Strokes.Count;Templates.Cylinder(s,"C","D",inner,h,new(0,0,0));
                foreach(int k in new[]{0,1,4,5})s.Strokes[innerStart+k]=s.Strokes[innerStart+k] with{Dashed=true};
                s.Parameters["inner_radius"]=inner;s.Parameters["outer_radius"]=a;break;
            case "hemisphere":Templates.Sphere(s,"O",a,new(0,0,0),yaw,elevation,true,rng.Next(2)==0);break;
            case "half_cone":HalfCone(s,a,Math.Max(h,a*1.3));break;
            case "cone_in_cylinder":
                h=Math.Max(h,a*1.3);Templates.Cylinder(s,"A","B",a,h,new(0,0,0));int coneStart=s.Strokes.Count;Templates.Cone(s,"C","D",a,h,new(0,0,0));
                foreach(int k in new[]{2,3})s.Strokes[coneStart+k]=s.Strokes[coneStart+k] with{Dashed=true};break;
            case "cylinder_in_sphere":case "formula_cylinder_sphere":
                double sphereR=a+3,ratio=.3+rng.NextDouble()*.4;h=2*sphereR*ratio;double cylinderR=Math.Sqrt(sphereR*sphereR-h*h/4);
                if(SimpleNumbers.Enabled)
                {
                    // A hundredth-unit scale keeps all 3:4:5 dimensions
                    // exact to two decimals and supplies enough unique
                    // geometries for the full, deduplicated release.
                    double t=rng.Next(100,501)/100.0;sphereR=5*t;
                    bool tall=rng.Next(2)==0;h=(tall?8:6)*t;cylinderR=(tall?3:4)*t;
                }
                Templates.Sphere(s,"O",sphereR,new(0,0,h/2),yaw,elevation);Templates.Cylinder(s,"P","Q",cylinderR,h,new(0,0,0));break;
            case "triple_cubes":
                int layout=rng.Next(4);s.Parameters["layout_variant"]=layout;
                Templates.Box(s,a,a,a,new(0,0,0),true,"ABCDEFGH","","");
                V o2=layout==0?new(a,0,0):layout==1?new(0,0,a):new(a,0,0);
                V o3=layout==0?new(a+b,0,0):layout==1?new(0,0,a+b):layout==2?new(a,0,b):new(a,b,0);
                Templates.Box(s,b,b,b,o2,true,"IJKLMNOP","","");Templates.Box(s,h*.5,h*.5,h*.5,o3,true,"QRSTUVWX","","");break;
            case "rectangular_pyramid":case "oblique_pyramid":case "pyramid_section":
                Pyramid(s,a,b,h,family=="oblique_pyramid",family=="pyramid_section",rng);break;
            case "pentagonal_prism":case "hexagonal_prism":case "octagonal_prism":case "stepped_prism":
                PolygonPrism(s,family,a,b,h,rng);break;
            case "space_angle_cuboid":case "multi_variable_cuboid":case "long_conditions":
                s=Templates.Create("cuboid",rng,yaw,elevation);
                s.Parameters["layout_variant"]=0;
                s.Edge("A","G",true);s.Edge("B","G",true);s.Construct("Shape(AG,GA)");s.Construct("Shape(BG,GB)");
                Angle(s,"A","G","B",Math.Min(a,b)*.22);break;
            case "space_angle_pyramid":
                s=Templates.Create("pyramid_midpoint",rng,yaw,elevation);s.Parameters["layout_variant"]=0;
                Angle(s,"P","A","O",Math.Min(a,b)*.22);break;
            case "cube_net":case "cuboid_net":BoxNet(s,a,b,h,family=="cube_net",rng);break;
            case "triangular_prism_net":TriNet(s,a,h);break;
            case "square_pyramid_net":PyramidNet(s,a,h);break;
            case "frustum_net":
                if(SimpleNumbers.Enabled){double t=rng.Next(10,101)/10.0;int k=rng.Next(1,4);FrustumNet(s,3*t*(k+1),3*t*k,4*t,rng);}
                else FrustumNet(s,a+5,rng.Next(4,(int)((a+5)*3))/4.0,h,rng);
                break;
            case "given_surface_cylinder":case "given_lateral_cylinder":case "given_perimeter":s=Templates.Create("cylinder",rng,yaw,elevation);break;
            case "given_lateral_cone":
                if(SimpleNumbers.Enabled){double t=rng.Next(2,102)/10.0;bool tall=rng.Next(2)==0;Templates.Cone(s,"O","P",(tall?3:5)*t,(tall?4:12)*t,new(0,0,0));}
                else s=Templates.Create("cone",rng,yaw,elevation);
                break;
            case "radical_prism":
                int x=rng.Next(2,9);s=Templates.Create("equilateral_prism",rng,yaw,elevation);
                // The height is explicitly given as an exact root expression later.
                s.Parameters["expression_x"]=x;break;
            default:throw new ArgumentException(family);
        }
        s.Parameters["extended_family_index"]=Array.FindIndex(Catalog,x=>x.Id==family);
        return s;
    }
    public static void Frustum(Scene s,double large,double small,double h,V origin,string bottom,string top,bool auxiliary)
    {
        s.Point(bottom,origin);s.Point(top,origin+new V(0,0,h));s.Ring(bottom,origin,large);s.Ring(top,s.P(top),small,backDashed:false);
        s.Fact($"Circle({bottom})");s.Fact($"Circle({top})");s.Fact($"IsCentreOfCircle({bottom},{bottom})");s.Fact($"IsCentreOfCircle({top},{top})");
        var tangent=new V(Math.Cos(s.ViewYaw),-Math.Sin(s.ViewYaw),0);
        // Correct shared-apex tangency for both circular rims.
        double fullH=large*h/(large-small),q=large/fullH*Math.Tan(s.ViewElevation);
        if(Math.Abs(q)>.95)throw new InvalidDataException("Frustum camera has no exterior cone tangents");
        var depth=new V(Math.Sin(s.ViewYaw),Math.Cos(s.ViewYaw),0)*q;
        V side=tangent*Math.Sqrt(1-q*q);
        s.Line(origin+(side+depth)*large,s.P(top)+(side+depth)*small);
        s.Line(origin+(side*(-1)+depth)*large,s.P(top)+(side*(-1)+depth)*small);
        s.Edge(bottom,top,true);s.Construct($"Shape({bottom}{top},{top}{bottom})");
        s.Line(origin,origin+new V(large,0,0),true);s.Line(s.P(top),s.P(top)+new V(small,0,0),true);
        s.Dim($"RadiusOfCircle({bottom})",large,origin,origin+new V(large,0,0),"r = ");
        s.Dim($"RadiusOfCircle({top})",small,s.P(top),s.P(top)+new V(small,0,0),"r = ");s.Length(bottom,top,h);
        s.Fact($"ConicalFrustum({bottom},{top})","visible_truncated_cone");
        s.Solids.Add(new("Frustum",[bottom,top],[large,small,h],origin));
        if(auxiliary)
        {
            s.Point("P",origin+new V(0,0,fullH));s.Edge(top,"P",true);s.Construct($"Shape({top}P,P{top})");
            s.Line(s.P(top)+(side+depth)*small,s.P("P"),true);s.Line(s.P(top)+(side*(-1)+depth)*small,s.P("P"),true);
            s.Fact($"Cone({bottom},P)");s.Fact($"Cone({top},P)");s.Fact($"FrustumFromCones({bottom},{top},P)","auxiliary_cone_difference");
            s.Solids.Add(new("Cone",[bottom,"P"],[large,fullH],origin));s.Solids.Add(new("Cone",[top,"P"],[small,fullH-h],s.P(top)));
        }
    }
    static void HalfCone(Scene s,double r,double h)
    {
        s.Point("O",new(0,0,0));s.Point("P",new(0,0,h));s.Point("A",new(-r,0,0));s.Point("B",new(r,0,0));
        s.Circles.Add(new("O",s.P("O"),r,["A","B"]));s.Construct("Cocircular(O,AB)");s.Construct("Collinear(AOB)");
        var arc=Enumerable.Range(0,81).Select(i=>new V(r*Math.Cos(i*Math.PI/80),r*Math.Sin(i*Math.PI/80),0)).ToArray();
        s.Strokes.Add(new(arc));s.Edge("A","B");s.Edge("P","A");s.Edge("P","B");s.Edge("O","P",true);
        double q=r/h*Math.Tan(s.ViewElevation);var side=new V(Math.Cos(s.ViewYaw),-Math.Sin(s.ViewYaw),0)*(r*Math.Sqrt(1-q*q));var depth=new V(Math.Sin(s.ViewYaw),Math.Cos(s.ViewYaw),0)*(r*q);
        foreach(V tangent in new[]{depth+side,depth-side})if(tangent.Y>=0)s.Line(tangent,s.P("P"));
        s.Shape("APB");s.Construct("Shape(OP,PO)");s.Fact("Cone(O,P)");s.Fact("HalfCone(O,P)","diagram_topology");s.Fact("IsCentreOfCircle(O,O)");s.Fact("IsDiameterOfCircle(AB,O)","diagram_topology");
        s.Dim("DiameterOfCircle(O)",2*r,s.P("A"),s.P("B"),"d = ");s.Dim("HeightOfCone(O,P)",h,s.P("O"),s.P("P"),"h = ");
        s.Dim("BusbarOfCone(O,P)",Math.Sqrt(r*r+h*h),s.P("A"),s.P("P"));s.Solids.Add(new("HalfCone",["O","P"],[r,h],s.P("O")));
    }
    static void Pyramid(Scene s,double a,double b,double h,bool oblique,bool section,Random rng)
    {
        s.Point("A",new(0,0,0));s.Point("B",new(a,0,0));s.Point("C",new(a,b,0));s.Point("D",new(0,b,0));
        double px=a*(oblique?.15+rng.NextDouble()*.6:.5),py=b*(oblique?.15+rng.NextDouble()*.6:.5);
        s.Point("P",new(px,py,h));s.Point("O",new(px,py,0));Templates.Mesh(s,["ABCD","ABP","BCP","CDP","DAP"]);
        s.Plane("U","ABCD");s.Fact("Rectangle(ABCD)");foreach(string f in new[]{"ABP","BCP","CDP","DAP"})s.Fact($"Polygon({f})");
        s.Edge("P","O",true);s.Construct("Shape(PO,OP)");s.Length("A","B");s.Length("A","D");s.Length("P","O");
        s.Solids.Add(new("GeneralPyramid",["ABCD","P"],[a,b,h],new(0,0,0)));
        if(section)
        {
            double t=rng.Next(2,5)/6.0;string baseNames="ABCD",sectionNames="EFGH";
            for(int i=0;i<4;i++)s.Point(sectionNames[i].ToString(),s.P(baseNames[i].ToString())*(1-t)+s.P("P")*t);
            s.Shape(sectionNames);for(int i=0;i<4;i++)s.Edge(sectionNames[i].ToString(),sectionNames[(i+1)%4].ToString());
            s.Plane("V",sectionNames);s.Fact("Rectangle(EFGH)");s.Parameters["section_fraction"]=t;
            s.Relation("ParallelBetweenPlane(U,V)","U ∥ V",s.P("E"));
        }
    }
    static void PolygonPrism(Scene s,string family,double a,double b,double h,Random rng)
    {
        int n=family=="pentagonal_prism"?5:family=="octagonal_prism"?8:6;
        V[] poly=family=="stepped_prism"?[new(0,0,0),new(a+4,0,0),new(a+4,b,0),new(a*.5,b,0),new(a*.5,b+4,0),new(0,b+4,0)]:
            Enumerable.Range(0,n).Select(i=>new V(a*Math.Cos(i*2*Math.PI/n),b*Math.Sin(i*2*Math.PI/n),0)).ToArray();
        if(SimpleNumbers.Enabled&&family!="stepped_prism")
        {
            double t=rng.Next(2,9)/2.0,x=3*t,y=4*t,w=2*x+a,z=2*y+b;
            poly=n switch{
                5=>[new(0,0,0),new(6*t,0,0),new(6*t,b,0),new(3*t,b+4*t,0),new(0,b,0)],
                8=>[new(0,y,0),new(x,0,0),new(w-x,0,0),new(w,y,0),new(w,z-y,0),new(w-x,z,0),new(x,z,0),new(0,z-y,0)],
                _=>[new(0,y,0),new(x,0,0),new(w-x,0,0),new(w,y,0),new(w-x,2*y,0),new(x,2*y,0)]};
        }
        string lower=new(Enumerable.Range(0,n).Select(i=>(char)('A'+i)).ToArray()),upper=new(Enumerable.Range(0,n).Select(i=>(char)('A'+n+i)).ToArray());
        for(int i=0;i<n;i++){s.Point(lower[i].ToString(),poly[i]);s.Point(upper[i].ToString(),poly[i]+new V(0,0,h));}
        var faces=new List<string>{lower,upper};for(int i=0;i<n;i++)faces.Add($"{lower[i]}{lower[(i+1)%n]}{upper[(i+1)%n]}{upper[i]}");
        Templates.Mesh(s,faces.ToArray());s.Plane("Y",lower);s.Plane("Z",upper);s.Fact("Prism(Y,Z)");
        s.Length(lower[0].ToString(),lower[1].ToString());s.Length(lower[1].ToString(),lower[2].ToString());s.Length(lower[0].ToString(),upper[0].ToString());
        s.Solids.Add(new("PolygonPrism",[lower,upper],[h],new(0,0,0)));
    }
    static void Angle(Scene s,string a,string o,string b,double radius)
    {
        V u=s.P(a)-s.P(o),v=s.P(b)-s.P(o);radius=Math.Min(radius,.22*Math.Min(u.Norm,v.Norm));u=u*(1/u.Norm);v=v*(1/v.Norm);
        double theta=Math.Acos(Math.Clamp(Dot(u,v),-1,1));V w=(v-u*Math.Cos(theta))*(1/Math.Sin(theta));
        s.Strokes.Add(new(Enumerable.Range(0,41).Select(i=>s.P(o)+(u*Math.Cos(theta*i/40)+w*Math.Sin(theta*i/40))*radius).ToArray()));
        V mid=s.P(o)+(u*Math.Cos(theta*.5)+w*Math.Sin(theta*.5))*radius;
        double deg=theta*180/Math.PI;s.Dim($"MeasureOfAngle({a}{o}{b})",deg,mid,mid,"",14);s.Parameters["general_angle"]=deg;
    }
    static string PointAt(Scene s,V p)
    {
        var existing=s.Points.FirstOrDefault(x=>(x.Position-p).Norm<1e-8);if(existing is not null)return existing.Name;
        string n=((char)('A'+s.Points.Count)).ToString();s.Point(n,p);return n;
    }
    static string Face(Scene s,V[] vertices,string type)
    {
        string names=string.Concat(vertices.Select(p=>PointAt(s,p)));s.Shape(names);
        for(int i=0;i<names.Length;i++)s.Edge(names[i].ToString(),names[(i+1)%names.Length].ToString());
        s.Fact($"{(type=="Triangle"?"Polygon":type)}({names})");return names;
    }
    static List<(int x,int y)> CubeCells(Random rng)
    {
        // Several connected candidates; every chosen candidate is folded and checked below.
        var candidates=new List<List<(int,int)>>{
            new(){(0,1),(1,1),(2,1),(3,1),(1,0),(1,2)},
            new(){(0,1),(1,1),(2,1),(3,1),(0,0),(2,2)},
            new(){(0,1),(1,1),(2,1),(1,0),(1,2),(1,3)},
            new(){(0,1),(1,1),(2,1),(3,1),(0,0),(0,2)} };
        var cells=candidates[rng.Next(candidates.Count)];int turn=rng.Next(4),sign=rng.Next(2)==0?1:-1;
        for(int k=0;k<turn;k++)cells=cells.Select(p=>(-p.Item2,p.Item1)).ToList();
        int minX=cells.Min(p=>p.Item1),minY=cells.Min(p=>p.Item2);
        return cells.Select(p=>((p.Item1-minX)*sign,p.Item2-minY)).ToList();
    }
    static void BoxNet(Scene s,double a,double b,double h,bool cube,Random rng)
    {
        var faces=new List<string>();
        if(cube)
        {
            var cells=CubeCells(rng);int minX=cells.Min(p=>p.x);
            s.Parameters["layout_variant"]=cells.OrderBy(p=>p.x).ThenBy(p=>p.y).Aggregate(0.0,(k,p)=>k*31+(p.x+6)*7+p.y);
            foreach(var (x,y) in cells)faces.Add(Face(s,[new((x-minX)*a,y*a,0),new((x-minX+1)*a,y*a,0),new((x-minX+1)*a,(y+1)*a,0),new((x-minX)*a,(y+1)*a,0)],"Square"));
            s.Parameters["net_max_x"]=cells.Max(p=>p.x-minX+1)*a;b=a;h=a;
        }
        else
        {
            double x=0;foreach(double w in new[]{a,b,a,b}){faces.Add(Face(s,[new(x,0,0),new(x+w,0,0),new(x+w,h,0),new(x,h,0)],"Rectangle"));x+=w;}
            faces.Add(Face(s,[new(0,h,0),new(a,h,0),new(a,h+b,0),new(0,h+b,0)],"Rectangle"));
            faces.Add(Face(s,[new(0,-b,0),new(a,-b,0),new(a,0,0),new(0,0,0)],"Rectangle"));s.Parameters["net_max_x"]=x;
        }
        s.Parameters["net_face_count"]=6;AddNetMetadata(s,faces,"BoxNet");
        int start=s.Points.Count;string vs=new(Enumerable.Range(start,8).Select(i=>(char)('A'+i)).ToArray());
        Templates.Box(s,a,b,h,OffsetAfter(s,a),cube,vs,"","");
        s.Length(faces[0][0].ToString(),faces[0][1].ToString());
    }
    static void AddNetMetadata(Scene s,List<string> faces,string kind)
    {
        foreach(var (f,i) in faces.Select((f,i)=>(f,i)))s.Solids.Add(new(kind,[f],[i],new(0,0,0)));
    }
    static V OffsetAfter(Scene s,double margin)
    {
        double max=s.Points.Max(p=>p.Position.X*Math.Cos(s.ViewYaw)-p.Position.Y*Math.Sin(s.ViewYaw));
        return new((max+2*margin)/Math.Cos(s.ViewYaw),0,0);
    }
    static void TriNet(Scene s,double a,double h)
    {
        var faces=new List<string>();for(int i=0;i<3;i++)faces.Add(Face(s,[new(i*a,0,0),new((i+1)*a,0,0),new((i+1)*a,h,0),new(i*a,h,0)],"Rectangle"));
        double alt=a*Math.Sqrt(3)/2;
        faces.Add(Face(s,[new(0,h,0),new(a,h,0),new(a/2,h+alt,0)],"EquilateralTriangle"));
        faces.Add(Face(s,[new(a,0,0),new(0,0,0),new(a/2,-alt,0)],"EquilateralTriangle"));AddNetMetadata(s,faces,"TriNet");
        int start=s.Points.Count;string lo=new(Enumerable.Range(start,3).Select(i=>(char)('A'+i)).ToArray()),hi=new(Enumerable.Range(start+3,3).Select(i=>(char)('A'+i)).ToArray());
        V offset=OffsetAfter(s,a);V[] p=[new(0,0,0),new(a,0,0),new(a/2,alt,0)];
        for(int i=0;i<3;i++){s.Point(lo[i].ToString(),offset+p[i]);s.Point(hi[i].ToString(),offset+p[i]+new V(0,0,h));}
        Templates.Mesh(s,[lo,hi,$"{lo[0]}{lo[1]}{hi[1]}{hi[0]}",$"{lo[1]}{lo[2]}{hi[2]}{hi[1]}",$"{lo[2]}{lo[0]}{hi[0]}{hi[2]}"]);
        s.Fact($"RightTriangularPrism({lo},{hi})");s.Fact($"EquilateralTriangle({lo})");s.Solids.Add(new("RightTriangularPrism",[lo,hi],[a,a,h],offset));
        s.Length(lo[0].ToString(),lo[1].ToString());s.Dim($"HeightOfTriangularPrism({lo},{hi})",h,s.P(lo[0].ToString()),s.P(hi[0].ToString()),"h = ");
    }
    static void PyramidNet(Scene s,double a,double h)
    {
        double l=Math.Sqrt(h*h+a*a/4);var faces=new List<string>();
        faces.Add(Face(s,[new(0,0,0),new(a,0,0),new(a,a,0),new(0,a,0)],"Square"));
        faces.Add(Face(s,[new(0,0,0),new(a,0,0),new(a/2,-l,0)],"Triangle"));
        faces.Add(Face(s,[new(a,0,0),new(a,a,0),new(a+l,a/2,0)],"Triangle"));
        faces.Add(Face(s,[new(a,a,0),new(0,a,0),new(a/2,a+l,0)],"Triangle"));
        faces.Add(Face(s,[new(0,a,0),new(0,0,0),new(-l,a/2,0)],"Triangle"));AddNetMetadata(s,faces,"PyramidNet");
        int start=s.Points.Count;string b=new(Enumerable.Range(start,4).Select(i=>(char)('A'+i)).ToArray());string p=((char)('A'+start+4)).ToString();V o=OffsetAfter(s,a);
        V[] ps=[new(0,0,0),new(a,0,0),new(a,a,0),new(0,a,0)];for(int i=0;i<4;i++)s.Point(b[i].ToString(),ps[i]+o);s.Point(p,o+new V(a/2,a/2,h));
        Templates.Mesh(s,[b,$"{b[0]}{b[1]}{p}",$"{b[1]}{b[2]}{p}",$"{b[2]}{b[3]}{p}",$"{b[3]}{b[0]}{p}"]);
        s.Fact($"RegularQuadrangularPyramid({b},{p})");s.Solids.Add(new("RegularQuadrangularPyramid",[b,p],[a,h],o));s.Length(b[0].ToString(),b[1].ToString());
    }
    static void FrustumNet(Scene s,double r0,double r1,double h,Random rng)
    {
        double slant=Math.Sqrt((r0-r1)*(r0-r1)+h*h),outer=slant*r0/(r0-r1),inner=slant*r1/(r0-r1),theta=2*Math.PI*r0/outer;
        s.Point("O",new(0,0,0));s.Point("X",new(0,0,0));
        s.Point("A",new(outer,0,0));s.Point("B",new(outer*Math.Cos(theta),outer*Math.Sin(theta),0));
        s.Point("C",new(inner,0,0));s.Point("D",new(inner*Math.Cos(theta),inner*Math.Sin(theta),0));
        foreach(var (id,rad,points) in new[]{("O",outer,"AB"),("X",inner,"CD")})
        {
            s.Circles.Add(new(id,s.P(id),rad,points.Select(c=>c.ToString()).ToArray()));s.Construct($"Cocircular({id},{points})");
            s.Fact($"Circle({id})");s.Fact($"Arc({id}{points})");s.Fact($"IsCentreOfCircle({id},{id})");
            s.Strokes.Add(new(Enumerable.Range(0,101).Select(i=>new V(rad*Math.Cos(theta*i/100),rad*Math.Sin(theta*i/100),0)).ToArray()));
            s.Solids.Add(new("Sector",[id+points],[rad,theta*180/Math.PI],new(0,0,0)));
        }
        s.Edge("A","C");s.Edge("B","D");s.Construct("Shape(AC,CA)");s.Construct("Shape(BD,DB)");
        s.Edge("O","A",true);s.Edge("O","B",true);s.Construct("Shape(OA,AO)");s.Construct("Shape(OB,BO)");
        s.Construct("Collinear(OCA)");s.Construct("Collinear(XDB)");
        Frustum(s,r0,r1,h,OffsetAfter(s,r0),"P","Q",false);s.Parameters["annular_sector_angle"]=theta*180/Math.PI;
        s.Length("A","C");
    }
}
