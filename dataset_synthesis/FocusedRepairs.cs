using System.Drawing;
using System.Text.Json;
using System.Text.RegularExpressions;
using R=HilbertReviewedV11;

namespace HilbertFull;

public static partial class FocusedV13
{
    static string[] ReviewFamilies=>Families.Where(f=>!CompletionFamilies.Contains(f)&&f is not ("multi_cuboids" or "cone_in_cylinder" or "two_hemispheres")).ToArray();
    sealed partial class B
    {
        public void NumericUnit(string attr,double physical,string unit,string role,PointF at,string prefix="")
        {
            double scale=unit switch{"m"=>100,"mm"=>.1,_=>1};
            double raw=physical/scale;
            if(Math.Abs(double.Parse(F(raw),System.Globalization.CultureInfo.InvariantCulture)-raw)>1e-7)
                throw new InvalidDataException("Independent unit value needs resampling");
            string section=Promote?"text_cdl":"image_cdl";Promote=false;
            string shown=unit.Replace("3","³").Replace("2","²");
            if(section=="text_cdl")Prose.Add($"The {role} is {F(raw)} {shown}.");
            else S.D.Text(prefix+F(raw)+" "+shown,at);
            Fact($"Equal({attr},{F(raw)})",section);
            Bindings.Add(new{attribute=attr,value=physical,printed=F(raw),role,unit,source=section=="text_cdl"?"prose":"diagram",at});
            S.Quantities.Add(new(attr,physical,section=="text_cdl"?"prose":"diagram",role));
        }
        public void SymbolUnit(string attr,string symbol,double physical,string unit,string role,PointF at)
        {
            double scale=unit=="m"?100:unit=="mm"?.1:1;
            Variables[symbol]=physical/scale;S.D.Text(symbol+" "+unit,at,"name");
            Fact($"Equal({attr},{symbol})");
            Bindings.Add(new{attribute=attr,value=physical,printed=symbol,expression=symbol,role,unit,source="diagram",at});
        }
    }
    static void ApplyFocusedRepairs(B b,string family)
    {
        if(family=="water_pour"){
            b.Fact("LiquidLevelRise(A,B,C,D)");
            if(b.S.Target["image_cdl"].Contains("Cuboid(EFGHMNOP)"))b.Fact("LiquidInCuboid(EFGHIJKL,EFGHMNOP)");
        }
        if(family is "water_two_tanks" or "water_reorientation"){
            b.Fact("LiquidInCuboid(ABCDEFGH,ABCDQRST)");b.Fact("LiquidInCuboid(IJKLMNOP,IJKLUVWX)");
            if(family=="water_reorientation")b.Fact("ReorientedCuboid(ABCDQRST,IJKLUVWX)","text_cdl");
        }
        if(family=="liquid_cones"){
            b.Fact("LiquidInCone(B,P,A,P)");b.Fact("LiquidInCone(D,Q,C,Q)");
        }
        if(family is "stepped_two_cuboids" or "tee_two_cuboids" or "stepped_prism"){
            // These are one physical frame. Do not merge points in separate
            // tank states, unrelated objects, or coincident parent-circle IDs.
            var names=new Dictionary<string,string>();
            foreach(var item in b.Points.OrderBy(x=>x.Key)){
                string first=b.Points.Where(p=>p.Value==item.Value).Select(p=>p.Key).Order().First();names[item.Key]=first;
            }
            string Rename(string s)=>Regex.Replace(s,@"\b[A-Z]+\b",m=>string.Concat(m.Value.Select(c=>names.GetValueOrDefault(c.ToString(),c.ToString()))));
            foreach(string section in b.S.Target.Keys.ToArray()){
                var values=b.S.Target[section].Select(Rename).Select(c=>{
                    var p=Regex.Match(c,@"^Coplanar\(([A-Z]),([A-Z]+)\)$");
                    if(p.Success)return $"Coplanar({p.Groups[1].Value},{new string(p.Groups[2].Value.Distinct().ToArray())})";
                    return c;
                }).Distinct().ToList();b.S.Target[section].Clear();b.S.Target[section].AddRange(values);
            }
            for(int i=0;i<b.S.Geometry.Count;i++){
                var g=b.S.Geometry[i];b.S.Geometry[i]=g with{Names=g.Names.Select(Rename).ToArray(),Points=g.Points?.GroupBy(p=>Rename(p.Key)).ToDictionary(x=>x.Key,x=>x.First().Value)};
            }
            for(int i=0;i<b.Bindings.Count;i++)b.Bindings[i]=JsonSerializer.Deserialize<JsonElement>(Rename(JsonSerializer.Serialize(b.Bindings[i],Json)));
            for(int i=0;i<b.Roles.Count;i++)b.Roles[i]=JsonSerializer.Deserialize<JsonElement>(Rename(JsonSerializer.Serialize(b.Roles[i],Json)));
            var points=b.Points.GroupBy(p=>Rename(p.Key)).ToDictionary(x=>x.Key,x=>x.First().Value);
            b.Points.Clear();foreach(var p in points)b.Points[p.Key]=p.Value;
            for(int i=0;i<b.S.Quantities.Count;i++)b.S.Quantities[i]=b.S.Quantities[i] with{Attribute=Rename(b.S.Quantities[i].Attribute)};
        }
    }

    static void Hole(B b,int k,double u)
    {
        double w=8*u,dep=5*u,h=6*u,r=(k%2==0?1:1.5)*u;float sc=30/(float)u;
        b.Box("ABCDEFGH",0,0,0,w,dep,h,240,590,sc,"cuboid with through hole");
        b.Cylinder("O","P",r,h,"hole parent");b.Points["O"]=new(w/2,dep/2,0);b.Points["P"]=new(w/2,dep/2,h);
        b.Fact("RemovedCylinderFromCuboid(ABCDEFGH,O,P)");
        b.Fact("Equal(HeightOfCylinder(O,P),LengthOfLine(AE))");
        float cx=240+(float)(w/2+.5*dep/2)*sc,top=590-(float)(h+.28*dep/2)*sc,bottom=590-(float)(.28*dep/2)*sc,rx=(float)r*sc;
        b.S.D.Ellipse(cx,top,rx,rx*.38f,fill:Color.White);b.S.D.Ellipse(cx,bottom,rx,rx*.38f,true);
        b.S.D.Line(new(cx-rx,top),new(cx-rx,bottom),true);b.S.D.Line(new(cx+rx,top),new(cx+rx,bottom),true);
        b.Numeric("LengthOfLine(AB)",w,"block front width",new(360,635));
        b.Numeric("LengthOfLine(BC)",dep,"block depth",new(610,570));
        b.Numeric("LengthOfLine(AE)",h,"block height",new(185,500));
        if(k%4==1){b.S.D.Line(new(cx,top),new(cx+rx,top));b.S.D.Ellipse(cx,top,2.8f,2.8f,fill:Color.Black);b.Numeric("RadiusOfCircle(P)",r,"hole radius",new(cx+65,top-65));}
        if(k%4==2){b.S.D.Line(new(cx-rx,top),new(cx+rx,top));b.Numeric("DiameterOfCircle(P)",2*r,"hole diameter",new(cx+65,top-65));}
    }

    static void ThreeQuarters(B b,int k,double u)
    {
        double r=5*u,h=12*u;float sc=25/(float)u;
        b.Cylinder("O","P",r,h,"three-quarter cylinder parent");b.Points["P"]=new(0,h,0);b.Fact("ThreeQuarterCylinder(O,P)");
        PointF Q(double x,double y,double z)=>new(250+(float)(x+.6*y)*sc,490-(float)(z+.3*y)*sc);
        R.V World(double t,double y)=>new(r*Math.Cos(t),y,r*Math.Sin(t));
        PointF Circle(double t,double y)=>Q(r*Math.Cos(t),y,r*Math.Sin(t));
        PointF[] Arc(double start,double end,double y)=>Enumerable.Range(0,91).Select(i=>Circle(start+(end-start)*i/90,y)).ToArray();
        var d=b.S.D;double tangent=Math.Atan2(2,-1),bottom=tangent+Math.PI;
        // Draw only the two visible parts of the retained 270-degree curved skin.
        // The rear cap is occluded: drawing its whole arc creates false crossings.
        d.Polygon(Arc(Math.PI/2,tangent,0).Concat(Arc(tangent,Math.PI/2,h)).ToArray(),Color.FromArgb(232,239,244));
        d.Polygon(Arc(bottom,2*Math.PI,0).Concat(Arc(2*Math.PI,bottom,h)).ToArray(),Color.FromArgb(219,230,238));
        var horizontal=new[]{new R.V(0,0,0),new R.V(r,0,0),new R.V(r,h,0),new R.V(0,h,0)};
        var vertical=new[]{new R.V(0,0,0),new R.V(0,h,0),new R.V(0,h,r),new R.V(0,0,r)};
        PointF Project(R.V p)=>Q(p.X,p.Y,p.Z);
        d.Polygon(horizontal.Select(Project).ToArray(),Color.FromArgb(247,249,251));
        d.Polygon(vertical.Select(Project).ToArray(),Color.FromArgb(231,236,241));
        d.Polygon(new[]{Q(0,0,0)}.Concat(Arc(Math.PI/2,2*Math.PI,0)).ToArray(),Color.White);
        var section=new[]{new R.V(0,0,0)}.Concat(Enumerable.Range(0,181).Select(i=>World(Math.PI/2+1.5*Math.PI*i/180,0))).ToArray();
        b.RelationEvidence.Add(new{kind="three_quarter_surface",retained_angle_degrees=270,removed_angle_degrees=90,radius=r,height=h,section,cut_faces=new[]{horizontal,vertical},visible_tangent=tangent,
            cut_face_probes=new[]{new{point=Q(r/2,h/2,0),rgb=new[]{247,249,251}},new{point=Q(0,h/2,r/2),rgb=new[]{231,236,241}}}});
        bool diameter=k%2==1;double start=diameter?-r:0,value=(diameter?2:1)*r;
        string attr=$"{(diameter?"Diameter":"Radius")}OfCircle(O)";
        d.SpanArrow(Q(start,0,0),Q(r,0,0));
        b.Numeric(attr,value,diameter?"retained cylinder diameter":"retained cylinder radius",new(diameter?260:315,diameter?540:530));
        b.Span(attr,new(start,0,0),new(r,0,0),new(0,0,0),r,diameter?"diameter":"radius",value);
        var front=World(bottom,0);var back=World(bottom,h);
        var label=b.AxialDimension("HeightOfCylinder(O,P)",front,back,Project(front),Project(back),h,F(h));
        b.Numeric("HeightOfCylinder(O,P)",h,"axis extrusion length",label);
    }

    static void SymbolVolume(B b,int k,double u)
    {
        double h1=26*u,h2=20*u,volume=90*u;
        b.Cylinder("A","B",2*u,h1,"left cylinder");b.Cylinder("C","D",Math.Sqrt(volume/(Math.PI*h2)),h2,"right cylinder");
        b.Points["C"]=new(12*u,0,0);b.Points["D"]=new(12*u,0,h2);
        Cyl(b.S.D,300,190,70,360);Cyl(b.S.D,650,310,50,240);
        b.SymbolUnit("HeightOfCylinder(A,B)","c",h1,"cm","left cylinder height",new(420,370));
        b.Numeric("HeightOfCylinder(C,D)",h2,"right cylinder height",new(765,430));
        b.NumericUnit("VolumeOfCylinder(C,D)",volume,"cm3","right cylinder volume",new(650,640),"V = ");
        if(k%2==1&&b.Prose.Count>0)b.Prose.Add("Find the height marked c.");
    }

    static void ConnectedBlocks(B b,int k,double u,bool language)
    {
        bool same=language&&k>=2;float dx=same?42:0;
        double leftW=(same?5:4)*u,rightX=leftW+3*u;
        b.Box("ABCDEFGH",0,0,0,leftW,4*u,6*u,180,550,42/(float)u,"left block");
        b.Box("IJKLMNOP",rightX,0,0,5*u,4*u,6*u,474+dx,550,42/(float)u,"right block");
        b.Points["Q"]=new(leftW,2*u,3*u);b.Points["R"]=new(rightX,2*u,3*u);
        b.Cylinder("Q","R",u,3*u,"connecting cylinder");var d=b.S.D;
        d.Line(new(390+dx,358.48f),new(474+dx,358.48f));d.Line(new(390+dx,442.48f),new(474+dx,442.48f));
        d.Line(new(474+dx,358.48f),new(516+dx,358.48f),true);d.Line(new(474+dx,442.48f),new(516+dx,442.48f),true);
        d.Arc(390+dx,400.48f,21,42,-90,180);d.Arc(390+dx,400.48f,21,42,90,180,true);d.Ellipse(516+dx,400.48f,21,42,true);
        b.Numeric("LengthOfLine(IJ)",5*u,"right block width",new(579+dx,590));
        b.Numeric("LengthOfLine(IM)",6*u,"right block height",new(785+dx,400));
        b.Numeric("LengthOfLine(JK)",4*u,"right block depth",new(765+dx,555));
        d.Line(new(390+dx,630),new(516+dx,630));d.Line(new(390+dx,620),new(390+dx,640));d.Line(new(516+dx,620),new(516+dx,640));
        b.Numeric("HeightOfCylinder(Q,R)",3*u,"connecting cylinder length",new(453+dx,665));
        if(k%4!=0){
            bool diameter=k%4==2;
            d.Line(new(516+dx,diameter?442.48f:400.48f),new(516+dx,358.48f));
            d.Ellipse(516+dx,400.48f,2.5f,2.5f,fill:Color.Black);
            b.NumericUnit($"{(diameter?"Diameter":"Radius")}OfCircle(R)",(diameter?2:1)*u,"cm","connector "+(diameter?"diameter":"radius"),new(450+dx,180),diameter?"d = ":"r = ");
        }
        if(same){
            b.Prose.Add("Both boxes are identical in size.");
            b.Fact("Equal(LengthOfLine(IJ),LengthOfLine(AB))","text_cdl");
            b.Fact("Equal(LengthOfLine(JK),LengthOfLine(BC))","text_cdl");
            b.Fact("Equal(LengthOfLine(IM),LengthOfLine(AE))","text_cdl");
        }
        b.C("Coplanar(U,BCFGQ)");b.C("Coplanar(V,ILPMR)");
    }

    static void WaterTanks(B b,int k,double u,bool rotate)
    {
        bool mixed=rotate&&k>=2; // Large-scale variant; all displayed lengths now use cm.
        double a=(mixed?400:8)*u,dep=(mixed?200:4)*u,H=(mixed?100:3)*u,level=(mixed?25:1)*u;
        double ra=rotate?H:5*u,rd=dep,rH=rotate?a:7*u,rl=rotate?a*dep*level/(ra*rd):2*u;
        float sc=(mixed?.7f:27f)/(float)u;
        Tank(b,"ABCDEFGH","ABCDQRST",a,dep,H,level,105,590,sc,"left");
        Tank(b,"IJKLMNOP","IJKLUVWX",ra,rd,rH,rl,600,590,sc,"right");
        if(mixed){
            b.NumericUnit("LengthOfLine(AE)",level,"cm","left tank water depth",new(65,575));
            b.NumericUnit("LengthOfLine(IU)",rH,"cm","right tank container height",new(545,430));
            b.NumericUnit("LengthOfLine(AB)",a,"cm","left tank length",new(230,640));
            b.NumericUnit("LengthOfLine(BC)",dep,"cm","left tank width",new(485,605));
            b.NumericUnit("LengthOfLine(AQ)",H,"cm","left tank container height",new(65,510));
            b.SymbolUnit("LengthOfLine(IM)","x",rl,"cm","right tank water depth",new(565,575));
        }else{
            b.Numeric("LengthOfLine(AE)",level,"left tank water depth",new(70,575));
            b.Numeric("LengthOfLine(IU)",rH,"right tank container height",new(560,490));
            if(rotate){b.Numeric("LengthOfLine(AB)",a,"left tank length",new(215,635));b.Numeric("LengthOfLine(BC)",dep,"left tank width",new(400,580));
                b.Numeric("LengthOfLine(AQ)",H,"left tank container height",new(65,520));
                b.Symbol("LengthOfLine(IM)","x",rl,"right tank water depth",new(585,575));}
        }
        if(rotate){
            b.Prose.Add("The same tank is turned upright. No water is added or lost.");
            b.Fact("Equal(VolumeOfCuboid(ABCDEFGH),VolumeOfCuboid(IJKLMNOP))","text_cdl");
            b.Fact("Equal(LengthOfLine(IJ),LengthOfLine(AQ))","text_cdl");
            b.Fact("Equal(LengthOfLine(JK),LengthOfLine(BC))","text_cdl");
            b.Fact("Equal(LengthOfLine(IU),LengthOfLine(AB))","text_cdl");
        }
    }
}
