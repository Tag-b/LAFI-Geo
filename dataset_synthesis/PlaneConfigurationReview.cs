using System.Text;
using System.Text.Json;
using HilbertAligned;
using HilbertText;
using T=HilbertText.Program;

namespace HilbertFull;

public static class PlaneConfigurationReview
{
    public static void SelfTest()
    {
        int count=0;
        foreach(string family in PlaneConfigurations.Families)for(int v=0;v<8;v++)for(int k=0;k<10;k++)
        {
            var rng=new Random(20261022+k*103+v*31);var s=PlaneConfigurations.Create(family,rng,-.52,.35,v);
            bool text=family!="intersecting_planes"&&k%2==1;
            var e=TextConditions.Apply(s,rng,false,!text) with{Request=""};
            TextConditions.RebindEvidence(s);e=ReviewPolicy.Normalize(e);e=RepairPolicy.Apply(e,family,text);PlaneConfigurations.Check(s);
            var names=s.Names(rng);var display=new Dictionary<string,string>(names);
            RepairPolicy.AssignHiddenPlaneNames(s,names,display);
            var target=RepairContract.Target(T.Target(s,names));DatasetV15Policy.CheckStructure(target);
            if((target["text_cdl"].Length>0)!=text)throw new Exception("Plane relation source transfer failed");
            if(s.Texts.Count(t=>t.Kind=="plane_name")!=s.Planes.Count)throw new Exception("Printed plane letters removed");
            if(!PlaneConfigurations.ShowsVertices(s)&&target["construction_cdl"].Length!=0)throw new Exception("Invisible corners invented");
            if(s.Planes.Any(p=>!target["image_cdl"].Contains($"Plane({names[p.Name]})")))throw new Exception("Visible plane name mismatch");
            count++;
        }
        void Reject(Action<Scene> mutate)
        {
            var s=PlaneConfigurations.Create("three_planes",new Random(12),-.52,.35,0);mutate(s);
            try{PlaneConfigurations.Check(s);}catch(InvalidDataException){return;}
            throw new Exception("Invalid plane annotation escaped validation");
        }
        Reject(s=>s.Clauses.RemoveAll(c=>c.Text=="PerpendicularBetweenPlane(V,W)"));
        Reject(s=>s.Fact("Prism(U,V)"));
        Reject(s=>s.Fact("PerpendicularBetweenPlane(U,V)"));
        Reject(s=>s.Texts.RemoveAll(t=>t.Text=="U ⊥ W"));
        Reject(s=>s.Construct("Shape(AB,BC,CD,DA)"));
        Reject(s=>{var p=s.Points[0];s.Points[0]=p with{Position=p.Position+new V(0,0,2)};});
        Console.WriteLine(JsonSerializer.Serialize(new{status="PASS",scenes=count,negative_checks=6,families=8,variants_per_family=8}));
    }

    public static void Run(string[] args)
    {
        string Opt(string key,string fallback){int i=Array.IndexOf(args,key);return i<0?fallback:args[i+1];}
        string root=Path.GetFullPath(Opt("--output","TaskGeoCDL/plane_configuration_review_20261022_v1"));
        if(Directory.Exists(root)&&Directory.EnumerateFileSystemEntries(root).Any()&&!args.Contains("--refresh-preview"))throw new IOException("Refusing nonempty output; --refresh-preview overwrites only the known preview files");
        Directory.CreateDirectory(root);Directory.CreateDirectory(Path.Combine(root,"images"));Directory.CreateDirectory(Path.Combine(root,"records"));
        using var manifest=new StreamWriter(Path.Combine(root,"manifest.jsonl"),false,new UTF8Encoding(false));
        int count=0;var rejects=new Dictionary<string,int>();
        foreach(string family in PlaneConfigurations.Families)for(int v=0;v<8;v++)
        {
            bool done=false;
            for(int attempt=0;attempt<300&&!done;attempt++)try
            {
                NaturalPolicy.Unlabeled=false;NaturalPolicy.Horizontal=false;SimpleNumbers.Enabled=true;
                var rng=new Random(202610224+Array.IndexOf(PlaneConfigurations.Families,family)*100003+v*1237+attempt*1009);
                double yaw=-.6+(rng.NextDouble()-.5)*.5,elevation=.35+rng.NextDouble()*.25;
                var s=PlaneConfigurations.Create(family,rng,yaw,elevation,v);
                bool prose=family!="intersecting_planes"&&v%3==1;
                var e=TextConditions.Apply(s,rng,false,!prose) with{Request=""};TextConditions.RebindEvidence(s);
                e=ReviewPolicy.Normalize(e);e=RepairPolicy.Apply(e,family,prose);e=SimpleNumbers.Apply(e);PlaneConfigurations.Check(s);
                var names=v%4==3?s.Names(rng):NaturalPolicy.CanonicalNames(s);var display=new Dictionary<string,string>(names);
                RepairPolicy.AssignHiddenPlaneNames(s,names,display);
                var target=RepairContract.Target(T.Target(s,names));DatasetV15Policy.CheckStructure(target);
                string[] given=e.GivenProse.Select(p=>Scene.Rename(p,display)).ToArray();
                var picture=T.Draw(e,display,given,"",v%2==1,rng,yaw,elevation,family);
                string id=$"plane_{count+1:000}",image=$"images/{id}.png",record=$"records/{id}.json";
                File.WriteAllBytes(Path.Combine(root,image),picture.Png);
                T.Write(Path.Combine(root,record),new{id,family,variant=v,variant_name=PlaneConfigurations.VariantName(v),image_path=image,target_cdl=target,
                    canonical_cdl=T.Target(s,new()),name_map=names,embedded_prose=given,canonical_given_prose=e.GivenProse,
                    coordinates=s.Points,planes=s.Planes,parameters=s.Parameters,clauses=s.Clauses,free_text=s.Texts,
                    text_placements=picture.Placements.Select(p=>p with{X=p.X+picture.DiagramX,Y=p.Y+picture.DiagramY}),
                    image_width=picture.Width,image_height=picture.Height,camera=new{yaw,elevation},
                    diagram_rect=new{x=picture.DiagramX,y=picture.DiagramY,width=picture.DiagramWidth,height=picture.DiagramHeight},review_render_audit=picture.ReviewAudit});
                manifest.WriteLine(JsonSerializer.Serialize(new{id,family,variant=v,image_path=image,record_path=record},T.Json));
                count++;done=true;
            }
            catch(InvalidDataException e){rejects[e.Message]=rejects.GetValueOrDefault(e.Message)+1;}
            if(!done){T.Write(Path.Combine(root,"failure.json"),new{family,v,rejects});throw new InvalidDataException("Plane preview exhausted");}
        }
        T.Write(Path.Combine(root,"generation_summary.json"),new{count,families=8,variants_per_family=8,review_only=true,training_set_generated=false,test_set_generated=false,rejects});
        string[] sources=["TaskGeoCDL/HilbertDatasetV15/Core/PlaneConfigurations.cs","TaskGeoCDL/HilbertDatasetV15/Core/Templates.cs",
            "TaskGeoCDL/HilbertDatasetV15/Core/Scene.cs","TaskGeoCDL/HilbertDatasetV15/PlaneWindowRendering.cs",
            "TaskGeoCDL/HilbertDatasetV15/FullProgram.cs","TaskGeoCDL/HilbertDatasetV15/DatasetV15Policy.cs",
            "TaskGeoCDL/HilbertDatasetV15/RepairPolicy.cs","TaskGeoCDL/HilbertDatasetV15/PlaneConfigurationReview.cs",
            "TaskGeoCDL/HilbertDatasetV15/ProjectionQuality.cs","scripts/audit_taskgeocdl_plane_configurations.py"];
        T.Write(Path.Combine(root,"protocol.json"),new{review_only=true,instruction=DatasetV15Policy.Instruction,
            source_sha256=sources.ToDictionary(p=>p,p=>T.Hash(File.ReadAllBytes(p)))});
        Console.WriteLine($"Generated {count} plane template previews at {root}");
    }
}
