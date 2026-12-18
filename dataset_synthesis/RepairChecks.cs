using HilbertAligned;
using HilbertText;

public static class RepairChecks
{
    static TextExample Example(Scene scene,string[]? prose=null)=>new(scene,"repair_check",prose??[],"",new(),new());
    static Scene Scene()=>new(){ViewYaw=-.6,ViewElevation=.2};
    public static void Run()
    {
        HilbertFull.PolyhedralTopologyChecks.Run();
        var prose=Scene();prose.Point("A",new(0,0,0));prose.Point("B",new(5,0,0));prose.Edge("A","B");prose.Length("A","B");
        prose.Clauses.Add(new("text_cdl","Equal(LengthOfLine(AB),5)","visible_embedded_prose",["prose:0"]));
        RepairPolicy.Apply(Example(prose,["AB has length 5 cm."]),"lines",true);
        if(prose.Measures.Count!=0||prose.Clauses.Any(c=>c.Section=="image_cdl"&&c.Text.Contains("LengthOfLine(AB)"))||!prose.Clauses.Any(c=>c.Section=="text_cdl"))throw new Exception("Duplicate prose fact was not transferred consistently");
        var shared=Scene();shared.Dim("RadiusOfCircle(O)",5,new(0,0,0),new(5,0,0));shared.Dim("RadiusOfCircle(O)",5,new(0,0,0),new(5,0,0));
        shared.Clauses.Add(new("text_cdl","Equal(RadiusOfCircle(O),5)","visible_embedded_prose",["prose:0"]));
        RepairPolicy.Apply(Example(shared,["The radius is 5 cm."]),"cone_in_cylinder",true);
        if(shared.Measures.Count!=0)throw new Exception("Aliased shared dimension survived prose transfer without an image fact");

        var span=Scene();span.Point("A",new(0,0,0));span.Point("B",new(10,0,0));span.Point("C",new(3,0,0));span.Edge("A","B");span.Length("A","B");
        RepairPolicy.Apply(Example(span),"lines",false);
        if(span.Measures.Count!=2||!span.Measures.Select(m=>m.Value).Order().SequenceEqual(new[]{3.0,7.0})||span.Clauses.Any(c=>c.Text=="Equal(LengthOfLine(AB),10)"))throw new Exception("Whole span target still competes with subspans");

        var cone=Scene();Templates.Cone(cone,"O","P",6.75,14.25,new(0,0,0));RepairPolicy.Apply(Example(cone),"cone",false);
        if(cone.Measures.Any(m=>m.Attribute.StartsWith("Busbar")))throw new Exception("Redundant long computed slant was retained");
        var essential=Scene();Templates.Cone(essential,"O","P",6.75,14.25,new(0,0,0));
        essential.Clauses.RemoveAll(c=>c.Text.StartsWith("Equal(HeightOfCone"));essential.Fact("Equal(HeightOfCone(O,P),h)");
        int height=essential.Measures.FindIndex(m=>m.Attribute.StartsWith("Height"));essential.Measures[height]=essential.Measures[height] with{DisplayValue="h"};
        RepairPolicy.Apply(Example(essential),"cone",false);
        if(!essential.Measures.Any(m=>m.Attribute.StartsWith("Busbar")))throw new Exception("An essential slant condition was discarded");

        var half=Scene();Templates.Sphere(half,"O",11.96,new(0,0,0),half.ViewYaw,half.ViewElevation,true);
        int diameter=half.Measures.FindIndex(m=>m.Attribute=="DiameterOfSphere(O)");half.Measures[diameter]=half.Measures[diameter] with{DisplayValue="x²"};
        half.Clauses.RemoveAll(c=>c.Text.StartsWith("Equal(Diameter"));half.Fact("Equal(DiameterOfSphere(O),Pow(x,2))");
        var ex=Example(half);ex.Variables["x"]=Math.Sqrt(23.92);ex=RepairPolicy.Apply(ex,"hemisphere",false);
        if(half.Measures.Any(m=>m.Attribute.StartsWith("Diameter"))||half.Measures.Single().Attribute!="RadiusOfSphere(O)"||Math.Abs(ex.Variables["x"]*ex.Variables["x"]-11.96)>1e-7)throw new Exception("Half-solid radius target and expression truth disagree");
        if(!half.Clauses.Any(c=>c.Section=="image_cdl"&&c.Text=="Hemisphere(O)"))throw new Exception("Hemisphere identity is missing from the parser target");
        if(half.Clauses.Any(c=>c.Text=="Sphere(O)"))throw new Exception("Hemisphere target still contains its redundant Sphere");
        var sphere=Scene();Templates.Sphere(sphere,"O",5,new(0,0,0),sphere.ViewYaw,sphere.ViewElevation);
        RepairPolicy.Apply(Example(sphere),"sphere",false);
        if(sphere.Clauses.Any(c=>c.Text.StartsWith("Hemisphere(")))throw new Exception("Full sphere was mislabeled as a hemisphere");
        if(!sphere.Clauses.Any(c=>c.Text=="Sphere(O)"))throw new Exception("Unrelated full sphere declaration was removed");
        var migration=HilbertFull.RepairContract.Target(new(){
            ["construction_cdl"]=["Cospherical(A)","Cospherical(B)","Cospherical(P)"],
            ["text_cdl"]=["Sphere(A)","Equal(RadiusOfSphere(A),3)"],
            ["image_cdl"]=["Sphere(A)","Hemisphere(A)","Sphere(B)","Hemisphere(B)","Sphere(P)"]});
        if(migration.Values.SelectMany(x=>x).Any(c=>c is "Sphere(A)" or "Sphere(B)")||
            !migration["image_cdl"].Contains("Sphere(P)")||!migration["image_cdl"].Contains("Hemisphere(A)")||
            !migration["image_cdl"].Contains("Hemisphere(B)")||!migration["text_cdl"].Contains("Equal(RadiusOfSphere(A),3)"))
            throw new Exception("Standalone hemisphere export lost properties or unrelated complete spheres");
        var longEssential=Scene();longEssential.Point("A",new(0,0,0));longEssential.Point("B",new(1.2345,0,0));longEssential.Length("A","B");
        bool resample=false;
        try{SimpleNumbers.Apply(Example(longEssential));}catch(InvalidDataException){resample=true;}
        if(!resample||longEssential.Measures.Count!=1||longEssential.Measures[0].Value!=1.2345)throw new Exception("Essential long dimension was rounded or deleted instead of resampled");

        var box=Scene();Templates.Box(box,4,6,8,new(0,0,0));var a=box.Points.Select(p=>p.Name).Concat(box.Planes.Select(p=>p.Name)).ToDictionary(x=>x,x=>x);
        var b=new Dictionary<string,string>(a){{"unused","unused"}};a["U"]="J";a["V"]="K";b["U"]="R";b["V"]="S";
        RepairPolicy.AssignHiddenPlaneNames(box,a,new(a));RepairPolicy.AssignHiddenPlaneNames(box,b,new(b));
        if(a["U"]!=b["U"]||a["V"]!=b["V"]||a["U"]!="U"||a["V"]!="V")throw new Exception("Hidden plane IDs depend on arbitrary incoming aliases");

        NaturalPolicy.Unlabeled=true;NaturalPolicy.Horizontal=false;
        var bad=new Scene();bad.Point("A",new(0,0,0));bad.Point("B",new(10,0,0));bad.Point("P",new(5,5,0));bad.Edge("A","B");
        bool rejected=false;
        try{new Renderer(900,700,0,0).Render(bad,new(),false,new(0));}
        catch(InvalidDataException e){rejected=e.Message.Contains("unrelated edge");}
        if(!rejected)throw new Exception("A nonincident point projected on an edge passed the guard");
        NaturalPolicy.Unlabeled=false;
        SimpleNumbers.Enabled=true;
        foreach(string family in new[]{"formula_cylinder_sphere","cylinder_in_sphere","frustum_net","given_lateral_cone"})
        {
            var keys=new HashSet<string>();
            for(int seed=0;seed<500;seed++)
            {
                var candidate=HilbertFull.ExtendedTemplates.Create(family,new Random(seed),-.6,.2);
                if(candidate.Measures.Any(m=>!SimpleNumbers.Short(m.PrintedValue)))throw new Exception("Simple-parameter sampler created a long dimension: "+family);
                keys.Add(string.Join(';',candidate.Solids.Select(s=>string.Join(',',s.Parameters))));
            }
            if(keys.Count<100)throw new Exception("Insufficient distinct full-release parameters: "+family);
        }
        foreach(string variant in new[]{"cone_unfold","sector_roll_cone"})
        {
            var keys=new HashSet<string>();
            for(int seed=0;seed<500;seed++)
            {
                var sample=HilbertNets.Templates.Make(variant,0,seed);
                if(sample.parts_for_audit_only.SelectMany(p=>p.measures).Any(m=>!SimpleNumbers.Short(m.expression)))throw new Exception("Process sampler created long visible decimals");
                var sector=sample.parts_for_audit_only.Single(p=>p.kind=="Sector");keys.Add(sector.radius+":"+sector.angle_degrees);
            }
            if(keys.Count<400)throw new Exception("Insufficient distinct process geometry parameters");
        }
        SimpleNumbers.Enabled=false;
        Console.WriteLine("PASS: prose deduplication, whole/subspan binding, redundant versus essential dimensions, hemisphere expression truth, deterministic plane names, nonincident projection rejection.");
    }
}
