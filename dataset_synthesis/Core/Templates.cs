namespace HilbertAligned;

public record Family(string Id,string Group,int[] SourceExamples,bool CompositionOnly=false);

public static class Templates
{
    public static readonly Family[] Catalog = [
        new("cylinder","round_solids",[5,230]), new("cone","round_solids",[1,10]),
        new("sphere","round_solids",[1070]), new("cube","polyhedra",[1090]),
        new("cuboid","polyhedra",[101,105]),new("square_pyramid","polyhedra",[103,114]),
        new("right_triangular_prism","prisms",[116]),new("equilateral_prism","prisms",[392]),
        new("isosceles_prism","prisms",[67,1455]),new("trapezoid_prism","prisms",[1146]),
        new("right_trapezoid_prism","prisms",[71,1459]),new("kite_prism","prisms",[97]),
        new("altitude_prism","prisms",[69,1457]),new("oblique_prism","prisms",[112]),
        new("pyramid_midpoint","sections",[44,114]),new("cylinder_diagonal","sections",[230]),
        new("cone_diameter_section","sections",[393]),new("sphere_section","sections",[1127]),
        new("cuboid_auxiliary_points","sections",[378]),new("circle_diameter","sections",[393]),
        new("two_cylinders","composites",[5]),new("three_cylinders","composites",[100]),
        new("cone_cylinder","composites",[104]),new("cone_hemisphere","composites",[104]),
        new("cylinder_sphere","composites",[104]),new("cuboid_cylinder_hole","composites",[101]),
        new("cube_sphere","composites",[1090]),new("cuboid_sphere","composites",[105]),
        new("folded_squares","spatial_relations",[550,1394]),
        new("parallel_planes","spatial_relations",[403]),new("perpendicular_planes","spatial_relations",[515]),
        new("three_planes","spatial_relations",[403,515]),
        new("intersecting_planes","spatial_relations",[520]),
        new("three_parallel_planes","spatial_relations",[403]),
        new("three_perpendicular_planes","spatial_relations",[515]),
        new("three_planes_oblique_cut","spatial_relations",[403,520]),
        new("four_parallel_planes","spatial_relations",[403]),
        new("line_perpendicular_plane","spatial_relations",[163,164]),
        new("line_parallel_plane","spatial_relations",[505,506]),
        new("parallel_lines","spatial_relations",[1146]),new("perpendicular_lines","spatial_relations",[1146]),
        new("offset_cylinders","heldout_composites",[5],true),
        new("cone_cylinder_sphere","heldout_composites",[100,104],true),
        new("paired_cuboids","heldout_composites",[101],true),
        new("cuboid_two_cylinders","heldout_composites",[101,100],true)
    ];
    private static double Number(Random r)=>NaturalPolicy.Number(r,3,18);
    public static Scene Create(string family,Random rng,double yaw,double elevation)
    {
        if(PlaneConfigurations.IsFamily(family))return PlaneConfigurations.Create(family,rng,yaw,elevation);
        var s=new Scene{ViewYaw=yaw,ViewElevation=elevation};double a=Number(rng),b=Number(rng),h=Number(rng);
        s.Parameters["a"]=a;s.Parameters["b"]=b;s.Parameters["h"]=h;
        switch(family)
        {
            case "cylinder":Cylinder(s,"O","P",a,h,new(0,0,0));break;
            case "cone":Cone(s,"O","P",a,h,new(0,0,0));break;
            case "sphere":Sphere(s,"O",a,new(0,0,0),yaw,elevation);break;
            case "cube":Box(s,a,a,a,new(0,0,0),true);break;
            case "cuboid":Box(s,a,b,h,new(0,0,0));break;
            case "square_pyramid":Pyramid(s,a,h,false);break;
            case "pyramid_midpoint":Pyramid(s,a,h,true);break;
            case "right_triangular_prism":TriPrism(s,a,b,h,"right");break;
            case "equilateral_prism":TriPrism(s,a,a,h,"equilateral");break;
            case "isosceles_prism":TriPrism(s,a,b,h,"isosceles");break;
            case "trapezoid_prism":QuadPrism(s,a,b,h,"trapezoid");break;
            case "right_trapezoid_prism":QuadPrism(s,a,b,h,"right_trapezoid");break;
            case "kite_prism":QuadPrism(s,a,b,h,"kite");break;
            case "altitude_prism":QuadPrism(s,a,b,h,"altitude");break;
            case "oblique_prism":QuadPrism(s,a,b,h,"oblique");break;
            case "two_cylinders":
                Cylinder(s,"A","B",a,h,new(0,0,0));Cylinder(s,"C","D",a*.6,b,new(0,0,h));break;
            case "three_cylinders":
                Cylinder(s,"A","B",a,h,new(0,0,0));Cylinder(s,"C","D",a*.55,b,new(0,0,h));Cylinder(s,"E","F",a*.8,h*.6,new(0,0,h+b));break;
            case "offset_cylinders":
                Cylinder(s,"A","B",a,h,new(0,0,0));Cylinder(s,"C","D",a*.4,b,new(a*.4,0,h));break;
            case "cone_cylinder":
                Cylinder(s,"A","B",a,h,new(0,0,0));Cone(s,"B","P",a,b,new(0,0,h));break;
            case "cone_hemisphere":
                Cone(s,"O","P",a,h,new(0,0,0));Sphere(s,"O",a,new(0,0,0),yaw,elevation,true,true);break;
            case "cylinder_sphere":
                Cylinder(s,"A","B",a,h,new(0,0,0));Sphere(s,"O",a,new(0,0,h+a),yaw,elevation);break;
            case "cone_cylinder_sphere":
                Cylinder(s,"A","B",a,h,new(0,0,0));Cone(s,"B","C",a,b,new(0,0,h));Sphere(s,"O",a,new(0,0,-a),yaw,elevation);break;
            case "cuboid_cylinder_hole":
                Box(s,a*2,b*2,h,new(-a,-b,0));Cylinder(s,"I","J",Math.Min(a,b)*.45,h,new(0,0,0));break;
            case "cube_sphere":
                Box(s,a*2,a*2,a*2,new(-a,-a,-a),true);Sphere(s,"O",a,new(0,0,0),yaw,elevation);break;
            case "cuboid_sphere":
                Box(s,a*2,b*2,h*2,new(-a,-b,-h));Sphere(s,"O",Math.Min(a,Math.Min(b,h))*.8,new(0,0,0),yaw,elevation);break;
            case "paired_cuboids":
                Box(s,a,b,h,new(0,0,0));Box(s,a*.6,b*.7,h*.5,new(0,0,h),false,"IJKLMNOP","W","X");break;
            case "cuboid_two_cylinders":
                Box(s,a*4,b*2,h,new(-a*2,-b,0));Cylinder(s,"I","J",Math.Min(a,b)*.4,b,new(-a,0,h));Cylinder(s,"K","L",Math.Min(a,b)*.4,h,new(a,0,h));break;
            case "sphere_section":
                Sphere(s,"O",a,new(0,0,0),yaw,elevation);s.Point("A",new(a,0,0));s.Point("B",new(-a,0,0));s.Edge("A","B",true);s.Fact("Circle(O)");s.Construct("Cocircular(O,AB)");s.Construct("Cospherical(O,AB)");s.Length("A","B");break;
            case "circle_diameter":
                s.Point("O",new(0,0,0));s.Point("A",new(a,0,0));s.Point("B",new(-a,0,0));s.Ring("O",s.P("O"),a,["A","B"],backDashed:false);s.Edge("A","B");s.Fact("Circle(O)");s.Fact("IsCentreOfCircle(O,O)");s.Fact("IsDiameterOfCircle(AB,O)","diagram_topology");s.Construct("Collinear(AOB)");s.Dim("DiameterOfCircle(O)",2*a,s.P("A"),s.P("B"),"d = ",28);break;
            case "cylinder_diagonal":
                if(SimpleNumbers.Enabled){
                    double t=rng.Next(50,401)/50.0;bool tall=rng.Next(2)==0;
                    a=(tall?5:3)*t/2;h=(tall?12:4)*t;
                    s.Parameters["a"]=a;s.Parameters["h"]=h;
                }
                Cylinder(s,"O","P",a,h,new(0,0,0));s.Point("A",new(-a,0,0));s.Point("B",new(a,0,0));s.Point("C",new(a,0,h));s.Edge("A","B",true);s.Edge("B","C");s.Edge("A","C");s.Shape("ABC");s.Construct("Collinear(AOB)");s.Construct("Cocircular(O,AB)");s.Fact("RightTriangle(ABC)","visible_right_angle");s.RightAngle("A","B","C");s.Length("A","C");break;
            case "cone_diameter_section":
                Cone(s,"O","P",a,a,new(0,0,0));s.Point("A",new(-a,0,0));s.Point("B",new(a,0,0));s.Edge("A","B",true);s.Edge("A","P");s.Edge("B","P");s.Shape("PAB");s.Construct("Cocircular(O,AB)");s.Construct("Collinear(AOB)");s.Fact("IsDiameterOfCircle(AB,O)","diagram_topology");s.RightAngle("A","P","B");s.Fact("IsoscelesRightTriangle(PAB)","visible_right_angle_and_equal_lengths");s.Length("P","A");s.Length("P","B");break;
            case "cuboid_auxiliary_points":
                Box(s,a,b,h,new(0,0,0));s.Point("P",new(a*.3,b*.5,h));s.Point("Q",new(a*.65,b*.5,h));s.Edge("P","Q");s.Construct("Shape(PQ,QP)");s.Fact("Point(P)","visible_name");s.Fact("Point(Q)","visible_name");s.Length("P","Q");break;
            case "folded_squares":Folded(s,a);break;
            case "line_perpendicular_plane":LinePlane(s,a,b,h,true);break;
            case "line_parallel_plane":LinePlane(s,a,b,h,false);break;
            case "parallel_lines":Lines(s,a,b,true);break;
            case "perpendicular_lines":Lines(s,a,b,false);break;
            default:throw new ArgumentException(family);
        }
        if(s.Measures.Count>1&&rng.Next(4)==0)
        {
            int k=rng.Next(s.Measures.Count);var m=s.Measures[k];string symbol=new[]{"x","y","z"}[rng.Next(3)];
            s.Measures[k]=m with{DisplayValue=symbol};
            int ci=s.Clauses.FindIndex(c=>c.Section=="image_cdl"&&c.Text.StartsWith($"Equal({m.Attribute},"));
            if(ci<0)throw new Exception("Unbound symbolic dimension");
            s.Clauses[ci]=s.Clauses[ci] with{Text=$"Equal({m.Attribute},{symbol})"};
        }
        return s;
    }
    public static void Cylinder(Scene s,string bottom,string top,double r,double h,V origin)
    {
        s.Point(bottom,origin);s.Point(top,origin+new V(0,0,h));s.Ring(bottom,origin,r);s.Ring(top,s.P(top),r,backDashed:false);
        var side=new V(Math.Cos(s.ViewYaw)*r,-Math.Sin(s.ViewYaw)*r,0);
        s.Line(origin-side,s.P(top)-side);s.Line(origin+side,s.P(top)+side);s.Edge(bottom,top,true);
        s.Construct($"Shape({bottom}{top},{top}{bottom})");s.Fact($"Cylinder({bottom},{top})");s.Fact($"IsCentreOfCircle({bottom},{bottom})");s.Fact($"IsCentreOfCircle({top},{top})");
        s.Line(origin,origin+new V(r,0,0),true);s.Dim($"RadiusOfCircle({bottom})",r,origin,origin+new V(r,0,0),"r = ",20);
        s.Dim($"HeightOfCylinder({bottom},{top})",h,origin,s.P(top),"h = ",24);
        s.Solids.Add(new("Cylinder",[bottom,top],[r,h],origin));
    }
    public static void Cone(Scene s,string center,string apex,double r,double h,V origin)
    {
        h=Math.Max(h,r);
        s.Point(center,origin);s.Point(apex,origin+new V(0,0,h));s.Ring(center,origin,r);
        double q=r/h*Math.Tan(s.ViewElevation);
        var side=new V(Math.Cos(s.ViewYaw),-Math.Sin(s.ViewYaw),0)*(r*Math.Sqrt(1-q*q));
        var depth=new V(Math.Sin(s.ViewYaw),Math.Cos(s.ViewYaw),0)*(r*q);
        s.Line(origin+depth-side,s.P(apex));s.Line(origin+depth+side,s.P(apex));s.Edge(center,apex,true);
        s.Line(origin+new V(r,0,0),s.P(apex),true);
        s.Line(origin,origin+new V(r,0,0),true);s.Construct($"Shape({center}{apex},{apex}{center})");s.Fact($"Cone({center},{apex})");s.Fact($"IsCentreOfCircle({center},{center})");
        s.Dim($"RadiusOfCircle({center})",r,origin,origin+new V(r,0,0),"r = ",18);
        s.Dim($"HeightOfCone({center},{apex})",h,origin,s.P(apex),"h = ",25);
        s.Dim($"BusbarOfCone({center},{apex})",Math.Sqrt(r*r+h*h),origin+new V(r,0,0),s.P(apex),"",24);
        s.Solids.Add(new("Cone",[center,apex],[r,h],origin));
    }
    public static void Sphere(Scene s,string center,double r,V origin,double yaw,double elev,bool half=false,bool down=false)
    {
        s.Point(center,origin);s.Ring(center,origin,r,backDashed:!half||!down);var ex=new V(Math.Cos(yaw),-Math.Sin(yaw),0);var ey=new V(Math.Sin(yaw)*Math.Sin(elev),Math.Cos(yaw)*Math.Sin(elev),Math.Cos(elev));
        var pts=Enumerable.Range(0,101).Select(i=>{double t=i*(half?Math.PI:Math.PI*2)/100;return origin+ex*(r*Math.Cos(t))+ey*(r*Math.Sin(t)*(down?-1:1));}).ToArray();s.Strokes.Add(new(pts));
        s.Construct($"Cospherical({center})");s.Fact($"{(half?"Hemisphere":"Sphere")}({center})");s.Fact($"IsCentreOfSphere({center},{center})");
        if(((int)Math.Round(r*100))%2==0){s.Line(origin-ex*r,origin+ex*r,true);s.Dim($"DiameterOfSphere({center})",2*r,origin-ex*r,origin+ex*r,"d = ",22);}
        else{s.Line(origin,origin+ex*r,true);s.Dim($"RadiusOfSphere({center})",r,origin,origin+ex*r,"r = ",20);}
        s.Solids.Add(new(half?"Hemisphere":"Sphere",[center],[r],origin));
    }
    public static void Box(Scene s,double a,double b,double h,V origin,bool cube=false,string vertices="ABCDEFGH",string u="U",string v="V")
    {
        var points=new V[]{new(0,0,0),new(a,0,0),new(a,b,0),new(0,b,0),new(0,0,h),new(a,0,h),new(a,b,h),new(0,b,h)};
        for(int i=0;i<8;i++)s.Point(vertices[i].ToString(),points[i]+origin);
        Mesh(s,HilbertFull.PolyhedralTopology.BoxFaces(vertices));
        if(u.Length>0)s.Plane(u,vertices[..4]);if(v.Length>0)s.Plane(v,vertices[4..]);s.Fact($"{(cube?"Cube":"Cuboid")}({vertices})");
        if(cube)s.Dim($"SideLengthOfCube({vertices})",a,s.P(vertices[0].ToString()),s.P(vertices[1].ToString()),"s = ");
        else s.Length(vertices[0].ToString(),vertices[1].ToString());
        s.Length(vertices[0].ToString(),vertices[3].ToString());s.Length(vertices[1].ToString(),vertices[5].ToString());
        s.Solids.Add(new(cube?"Cube":"Cuboid",[vertices],[a,b,h],origin));
    }
    public static void Mesh(Scene s,string[] faces)
    {
        var edgeFaces=new Dictionary<string,List<bool>>();
        var all=faces.SelectMany(f=>f).Distinct().Select(c=>s.P(c.ToString())).ToArray();
        V center=all.Aggregate(new V(0,0,0),(x,y)=>x+y)*(1.0/all.Length);
        V camera=new(-Math.Sin(s.ViewYaw)*Math.Cos(s.ViewElevation),-Math.Cos(s.ViewYaw)*Math.Cos(s.ViewElevation),Math.Sin(s.ViewElevation));
        double Dot(V a,V b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
        foreach(string face in faces)
        {
            s.Shape(face);
            V p=s.P(face[0].ToString()),u=s.P(face[1].ToString())-p,v=s.P(face[2].ToString())-p;
            V normal=new(u.Y*v.Z-u.Z*v.Y,u.Z*v.X-u.X*v.Z,u.X*v.Y-u.Y*v.X);
            V faceCenter=face.Select(c=>s.P(c.ToString())).Aggregate(new V(0,0,0),(x,y)=>x+y)*(1.0/face.Length);
            if(Dot(normal,faceCenter-center)<0)normal=normal*(-1);
            bool visible=faces.Length<=2||Dot(normal,camera)>0;
            for(int i=0;i<face.Length;i++)
            {
                char a=face[i],b=face[(i+1)%face.Length];string key=string.Concat(new[]{a,b}.Order());
                if(!edgeFaces.ContainsKey(key))edgeFaces[key]=[];edgeFaces[key].Add(visible);
            }
        }
        foreach(var (edge,visible) in edgeFaces)s.Edge(edge[0].ToString(),edge[1].ToString(),!visible.Any(x=>x));
    }
    private static void Pyramid(Scene s,double a,double h,bool midpoint)
    {
        s.Point("A",new(0,0,0));s.Point("B",new(a,0,0));s.Point("C",new(a,a,0));s.Point("D",new(0,a,0));s.Point("P",new(a/2,a/2,h));
        Mesh(s,["ABCD","ABP","BCP","CDP","DAP"]);s.Plane("U","ABCD");s.Fact("RegularQuadrangularPyramid(ABCD,P)");
        s.Length("A","B");s.Length("A","D");s.Length("P","B");s.Length("P","C");
        s.Point("O",new(a/2,a/2,0));s.Edge("P","O",true);s.Dim("HeightOfQuadrangularPyramid(ABCD,P)",h,s.P("P"),s.P("O"),"h = ",22);
        if(midpoint)
        {
            s.Edge("A","C",true);s.Construct("Collinear(AOC)");
            s.Length("A","O");s.Length("O","C");s.Fact("IsMidpointOfLine(O,AC)","visible_equal_lengths_and_collinearity");
        }
        // Numeric equality of base sides and lateral edges makes the regular shape convention explicit.
        s.Solids.Add(new("RegularQuadrangularPyramid",["ABCD","P"],[a,h],new(0,0,0)));
    }
    private static void TriPrism(Scene s,double a,double b,double h,string kind)
    {
        V[] tri=kind switch {"equilateral"=>[new(0,0,0),new(a,0,0),new(a/2,a*Math.Sqrt(3)/2,0)],"isosceles"=>[new(0,0,0),new(a,0,0),new(a/2,b,0)],_=>[new(0,0,0),new(a,0,0),new(0,b,0)]};
        for(int i=0;i<3;i++){s.Point(((char)('A'+i)).ToString(),tri[i]);s.Point(((char)('D'+i)).ToString(),tri[i]+new V(0,0,h));}
        Mesh(s,["ABC","DEF","ABED","BCFE","CADF"]);s.Plane("U","ABC");s.Plane("V","DEF");s.Fact("RightTriangularPrism(ABC,DEF)");s.Fact("Prism(U,V)");
        foreach(var edge in new[]{("A","B"),("B","C"),("C","A")})s.Length(edge.Item1,edge.Item2);
        s.Dim("HeightOfTriangularPrism(ABC,DEF)",h,s.P("A"),s.P("D"),"h = ");
        if(kind=="right"){s.RightAngle("B","A","C");s.Fact("RightTriangle(BAC)","visible_right_angle");}
        else
        {
            s.Fact(kind=="equilateral"?"EquilateralTriangle(ABC)":"IsoscelesTriangle(CAB)","visible_equal_lengths");
            s.Point("M",new(a/2,0,0));s.Edge("C","M",true);s.Construct("Collinear(AMB)");s.RightAngle("C","M","A");
            s.Dim("HeightOfTriangle(CAB)",(s.P("C")-s.P("M")).Norm,s.P("C"),s.P("M"),"h = ");
        }
        s.Solids.Add(new("RightTriangularPrism",["ABC","DEF"],[a,b,h],new(0,0,0)));
    }
    private static void QuadPrism(Scene s,double a,double b,double h,string kind)
    {
        double depth=b,top=a*.6;V[] bottom=kind=="kite"?[new(0,-b,0),new(a,0,0),new(0,b*.7,0),new(-a,0,0)]:[new(0,0,0),new(a,0,0),new((kind is "right_trapezoid" or "altitude")?top:(a+top)/2,depth,0),new((kind is "right_trapezoid" or "altitude")?0:(a-top)/2,depth,0)];
        if(SimpleNumbers.Enabled&&kind is "trapezoid" or "oblique")
        {
            // Isosceles trapezoid: each offset/height/leg is a 3:4:5
            // triangle. Sample physical parameters, not rounded side labels.
            double t=Math.Max(.5,Math.Floor(b/4)*.5);
            top=a; a=top+6*t; depth=4*t;b=depth;
            bottom=[new(0,0,0),new(a,0,0),new(a-3*t,depth,0),new(3*t,depth,0)];
        }
        if(SimpleNumbers.Enabled&&kind=="kite")
        {
            // Unequal 5:12:13 and 9:12:15 triangles give short sides.
            double t=Math.Max(.5,Math.Floor(a/3)*.5);a=12*t;b=9*t;
            bottom=[new(0,-9*t,0),new(12*t,0,0),new(0,5*t,0),new(-12*t,0,0)];
        }
        V shift=kind=="oblique"?new(a*.4,b*.3,h):new(0,0,h);
        if(SimpleNumbers.Enabled&&kind=="oblique")
        {
            double t=Math.Max(.5,Math.Floor(h/4)*.5);h=4*t;
            shift=new(3*t,0,h);
        }
        for(int i=0;i<4;i++){s.Point(((char)('A'+i)).ToString(),bottom[i]);s.Point(((char)('E'+i)).ToString(),bottom[i]+shift);}
        Mesh(s,["ABCD","EFGH","ABFE","BCGF","CDHG","DAEH"]);s.Plane("U","ABCD");s.Plane("V","EFGH");s.Fact("Prism(U,V)");
        if(kind!="oblique")s.Fact("RightQuadrangularPrism(ABCD,EFGH)");
        if(kind=="kite")
        {s.Fact("Kite(ABCD)","visible_equal_lengths");foreach(var e in new[]{("A","B"),("A","D"),("C","B"),("C","D")})s.Length(e.Item1,e.Item2);}
        else
        {
            s.Fact(kind=="right_trapezoid"?"RightTrapezoid(DABC)":"Trapezoid(DABC)","visible_parallel_symbol");
            s.Relation("ParallelBetweenLine(AB,DC)","AB ∥ DC",new(a/2,-b*.3,0));
            s.Length("A","B");s.Length("D","C");s.Length("A","D");
            if(kind is "right_trapezoid" or "altitude"){s.RightAngle("A","D","C");s.Fact("PerpendicularBetweenLine(AD,DC)","visible_right_angle");}
        }
        s.Length("A","E");
        if(kind=="altitude")
        {
            s.Point("I",new(top/2,depth,0));s.Point("J",new(top/2,0,0));s.Edge("I","J",true);s.Construct("Collinear(DIC)");s.Construct("Collinear(AJB)");s.RightAngle("A","J","I");
            s.Fact("IsAltitudeOfQuadrilateral(IJ,DABC)","visible_right_angle_and_collinearity");s.Dim("HeightOfQuadrilateral(DABC)",depth,s.P("I"),s.P("J"),"h = ");
        }
        s.Solids.Add(new(kind=="oblique"?"ObliquePrism":"RightQuadrangularPrism",["ABCD","EFGH"],[a,b,h],new(0,0,0)));
    }
    private static void Folded(Scene s,double a)
    {
        foreach(var (n,p) in new (string,V)[]{("A",new(0,0,0)),("B",new(a,0,0)),("C",new(a,a,0)),("D",new(0,a,0)),("E",new(0,a,a)),("F",new(a,a,a))})s.Point(n,p);
        Mesh(s,["ABCD","CDEF"]);s.Plane("U","ABCD");s.Plane("V","CDEF");s.Fact("Square(ABCD)","visible_equal_lengths");s.Fact("Square(CDEF)","visible_equal_lengths");
        foreach(var e in new[]{("A","B"),("B","C"),("C","D"),("D","A"),("D","E"),("E","F"),("F","C")})s.Length(e.Item1,e.Item2);
        s.RightAngle("A","B","C");s.RightAngle("D","E","F");s.Relation("PerpendicularBetweenPlane(U,V)","U ⊥ V",new(a*.5,a*.5,a*1.4));
    }
    private static void FlatPlane(Scene s,string vertices,string name,V origin,V x,V y)
    {
        s.Point(vertices[0].ToString(),origin);s.Point(vertices[1].ToString(),origin+x);s.Point(vertices[2].ToString(),origin+x+y);s.Point(vertices[3].ToString(),origin+y);
        Mesh(s,[vertices]);s.Plane(name,vertices);s.Fact($"Plane({name})","visible_name");
    }
    private static void LinePlane(Scene s,double a,double b,double h,bool perpendicular)
    {
        FlatPlane(s,"ABCD","U",new(0,0,0),new(a,0,0),new(0,b,0));s.Point("E",new(a*.5,b*.5,perpendicular?0:h));s.Point("F",perpendicular?new(a*.5,b*.5,h):new(a*1.5,b*.5,h));s.Edge("E","F");s.Construct("Shape(EF,FE)");s.Length("E","F");
        s.Relation($"{(perpendicular?"Perpendicular":"Parallel")}BetweenLineAndPlane(EF,U)",$"EF {(perpendicular?"⊥":"∥")} U",new(a*1.2,0,h));
    }
    private static void Lines(Scene s,double a,double b,bool parallel)
    {
        s.Point("A",new(0,0,0));s.Point("B",new(a,0,0));s.Edge("A","B");s.Construct("Shape(AB,BA)");
        s.Point("C",parallel?new(0,b,0):new(a*.5,-b,0));s.Point("D",parallel?new(a,b,0):new(a*.5,b,0));s.Edge("C","D");s.Construct("Shape(CD,DC)");s.Length("A","B");s.Length("C","D");
        s.Relation($"{(parallel?"Parallel":"Perpendicular")}BetweenLine(AB,CD)",$"AB {(parallel?"∥":"⊥")} CD",new(a*.5,-b*.5,b*.5));
    }
}
