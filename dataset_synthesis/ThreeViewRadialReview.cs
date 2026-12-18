using System.Text;
using System.Text.Json;
using HilbertText;
using T=HilbertText.Program;

namespace HilbertFull;

public static class ThreeViewRadialReview
{
    public static void Run(string[] args)
    {
        string Opt(string key,string fallback){int i=Array.IndexOf(args,key);return i<0?fallback:args[i+1];}
        string root=Path.GetFullPath(Opt("--output","TaskGeoCDL/three_view_radial_review_20261022_v1"));
        if(Directory.Exists(root)&&Directory.EnumerateFileSystemEntries(root).Any())throw new IOException("Refusing nonempty output");
        int per=int.Parse(Opt("--per-variant","2")),seed=int.Parse(Opt("--seed","2026102219"));
        if(per<1)throw new ArgumentOutOfRangeException(nameof(per));
        string[] families=Opt("--family",string.Join(',',ThreeViews.RadialFamilies)).Split(',');
        if(families.Length!=families.Distinct().Count()||families.Any(f=>!ThreeViews.HasRadialVariants(f)))throw new ArgumentException("Use round-solid orthographic families");
        Directory.CreateDirectory(root);foreach(string part in new[]{"images","cdl","records","exports"})Directory.CreateDirectory(Path.Combine(root,part));
        SimpleNumbers.Enabled=true;
        var sources=new[]{"TaskGeoCDL/HilbertDatasetV15/ThreeViews.cs","TaskGeoCDL/HilbertDatasetV15/ThreeViewRadialReview.cs",
            "TaskGeoCDL/HilbertDatasetV15/FullProgram.cs","TaskGeoCDL/HilbertDatasetV15/Program.cs",
            "TaskGeoCDL/HilbertDatasetV15/RepairContract.cs","TaskGeoCDL/HilbertDatasetV15/DatasetV15Policy.cs",
            "TaskGeoCDL/HilbertDatasetV15/DatasetScheduleChecks.cs","TaskGeoCDL/HilbertDatasetV15/Core/Templates.cs",
            "TaskGeoCDL/HilbertDatasetV15/RepairPolicy.cs","TaskGeoCDL/HilbertDatasetV15/SimpleNumbers.cs",
            "evaluate/taskgeocdl_extended_v9/schema.py","evaluate/taskgeocdl_extended_v8/schema.py"};
        T.Write(Path.Combine(root,"protocol.json"),new{schema_version=RepairContract.SchemaVersion,instruction=DatasetV15Policy.Instruction,
            families,variants=Enumerable.Range(0,ThreeViews.RadialVariantCount).Select(ThreeViews.CylinderRadialVariantName),
            per_variant=per,seed,review_only=true,training_performed=false,test_set_generated=false,
            source_policy="Independent synthetic round solids. Paired preview images share physical geometry and differ in radius/diameter spans; no benchmark image or gold copied.",
            source_sha256=sources.ToDictionary(p=>p,p=>T.Hash(File.ReadAllBytes(p)))});
        using var manifest=new StreamWriter(Path.Combine(root,"manifest.jsonl"),false,new UTF8Encoding(false));
        using var parser=new StreamWriter(Path.Combine(root,"exports/review.parser.jsonl"),false,new UTF8Encoding(false));
        using var messages=new StreamWriter(Path.Combine(root,"exports/review.messages.jsonl"),false,new UTF8Encoding(false));
        var hashes=new HashSet<string>();var rejects=new Dictionary<string,int>();int index=0;
        foreach(string family in families)for(int rep=0;rep<per;rep++)for(int variant=0;variant<ThreeViews.RadialVariantCount;variant++){
            bool done=false;
            for(int attempt=0;attempt<500&&!done;attempt++)try{
                // Matched diameter/radius previews have the same sampled cylinder.
                int sampleSeed=unchecked(seed+Array.IndexOf(families,family)*100003+rep*1009+(variant/2)*137+attempt*9719);var rng=new Random(sampleSeed);
                var scene=ThreeViews.Create(family,rng,variant);
                var example=TextConditions.Apply(scene,rng,false,true) with{Request=""};
                TextConditions.RebindEvidence(scene);example=ReviewPolicy.Normalize(example);
                example=RepairPolicy.Apply(example,family,true);example=SimpleNumbers.Apply(example);
                for(int i=0;i<scene.Measures.Count;i++)scene.Measures[i]=scene.Measures[i] with{Prefix=""};
                var names=ThreeViews.Names(family);var target=RepairContract.Target(T.Target(scene,names));
                var picture=T.Draw(example,names,[],"",rep%2==1,rng,0,.35,family);
                string digest=T.Hash(picture.Png);if(!hashes.Add(digest))throw new InvalidDataException("duplicate PNG");
                string id=$"three_view_radial_{index+1:00000}",ip=$"images/{id}.png",cp=$"cdl/{id}.json",rp=$"records/{id}.json";
                string text=JsonSerializer.Serialize(target,T.Json),layout=ThreeViews.CylinderRadialVariantName(variant),pair=$"{family}_pair_{rep}_{variant/2}";
                object payload=new{schema="legacy",family,name_map=names,radial_variant=variant,layout,pair_id=pair,
                    input_representation="three_orthographic_views",embedded_prose=Array.Empty<string>(),
                    diagram_rect=new{x=picture.DiagramX,y=picture.DiagramY,width=picture.DiagramWidth,height=picture.DiagramHeight},
                    image_width=picture.Width,image_height=picture.Height,
                    text_placements=picture.Placements.Select(p=>p with{X=p.X+picture.DiagramX,Y=p.Y+picture.DiagramY}),
                    orthographic_projection_for_audit_only=new{panels=picture.Orthographic!.Panels,strokes=picture.Orthographic.Strokes,dimensions=picture.Orthographic.Dimensions},
                    coordinates_for_audit_only=scene.Points,solids_for_audit_only=scene.Solids,circles_for_audit_only=scene.Circles,
                    measures_for_audit_only=scene.Measures,parameters_for_audit_only=scene.Parameters,
                    variable_values_for_audit_only=example.Variables,quantity_expressions_for_audit_only=example.QuantityExpressions};
                File.WriteAllBytes(Path.Combine(root,ip),picture.Png);T.Write(Path.Combine(root,cp),target);
                T.Write(Path.Combine(root,rp),new{id,family,variant,layout,pair_id=pair,image_path=ip,cdl_path=cp,
                    target_cdl=target,image_sha256=digest,target_sha256=T.HashText(text),sample_seed=sampleSeed,payload});
                manifest.WriteLine(JsonSerializer.Serialize(new{id,family,variant,layout,pair_id=pair,image_path=ip,cdl_path=cp,record_path=rp,image_sha256=digest},T.Json));
                parser.WriteLine(JsonSerializer.Serialize(new{id,image_path=ip,instruction=DatasetV15Policy.Instruction,target_text=text,target_cdl=target},T.Json));
                messages.WriteLine(JsonSerializer.Serialize(new{id,images=new[]{ip},messages=new[]{new{role="user",content="<image>\n"+DatasetV15Policy.Instruction},new{role="assistant",content=text}}},T.Json));
                done=true;index++;
            }catch(InvalidDataException e){rejects[e.Message]=rejects.GetValueOrDefault(e.Message)+1;}
            if(!done){T.Write(Path.Combine(root,"generation_failure.json"),new{variant,index,rejects});throw new InvalidDataException("Radial preview variants exhausted");}
        }
        T.Write(Path.Combine(root,"generation_summary.json"),new{count=index,families,variants=ThreeViews.RadialVariantCount,status="GENERATED_AUDIT_PENDING",rejects});
        Console.WriteLine($"Generated {index} round-solid orthographic radial previews");
    }
}
