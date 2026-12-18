using HilbertAligned;
using HilbertText;
using System.Text.RegularExpressions;

public static class ReviewPolicy
{
    public const string Version="reviewed-v9-20261019";
    public const string Instruction=RepairPolicy.Instruction;

    public static Dictionary<string,string> Normalize(Scene scene)
    {
        var aliases=new Dictionary<string,string>();
        foreach(var group in NaturalPolicy.PointGroups(scene))
        {
            // Different radii at a common centre represent different circles.
            // Collapsing their identifiers would create contradictory radii.
            var circles=scene.Circles.Where(c=>group.Any(p=>p.Name==c.Name)).ToArray();
            if(circles.Select(c=>Math.Round(c.Radius,7)).Distinct().Count()>1)continue;
            foreach(var point in group.Skip(1))aliases[point.Name]=group[0].Name;
        }
        if(aliases.Count==0){NetCorrespondence.Apply(scene);return aliases;}
        string N(string text)=>Scene.Rename(text,aliases);
        var points=scene.Points.Select(p=>p with{Name=N(p.Name)}).DistinctBy(p=>p.Name).ToArray();
        scene.Points.Clear();scene.Points.AddRange(points);
        for(int i=0;i<scene.Clauses.Count;i++)scene.Clauses[i]=scene.Clauses[i] with{Text=N(scene.Clauses[i].Text)};
        for(int i=0;i<scene.Measures.Count;i++)scene.Measures[i]=scene.Measures[i] with{Attribute=N(scene.Measures[i].Attribute)};
        for(int i=0;i<scene.Texts.Count;i++)scene.Texts[i]=scene.Texts[i] with{Text=N(scene.Texts[i].Text)};
        for(int i=0;i<scene.Solids.Count;i++)scene.Solids[i]=scene.Solids[i] with{Names=scene.Solids[i].Names.Select(N).ToArray()};
        for(int i=0;i<scene.Planes.Count;i++)scene.Planes[i]=scene.Planes[i] with{Vertices=N(scene.Planes[i].Vertices)};
        var normalizedCircles=scene.Circles.Select(c=>c with{Name=N(c.Name),RimPoints=c.RimPoints.Select(N).ToArray()}).DistinctBy(c=>(c.Name,Math.Round(c.Radius,7))).ToArray();
        scene.Circles.Clear();scene.Circles.AddRange(normalizedCircles);
        NetCorrespondence.Apply(scene);return aliases;
    }

    public static TextExample Normalize(TextExample example)
    {
        var aliases=Normalize(example.Scene);
        if(aliases.Count==0)return example;
        return example with{GivenProse=example.GivenProse.Select(p=>Scene.Rename(p,aliases)).ToArray(),Request=Scene.Rename(example.Request,aliases),QuantityExpressions=example.QuantityExpressions.GroupBy(p=>Scene.Rename(p.Key,aliases)).ToDictionary(g=>g.Key,g=>g.First().Value),AdditionalGivens=example.AdditionalGivens.Select(g=>g with{Clause=Scene.Rename(g.Clause,aliases)}).ToList()};
    }

    public static string PlaneText(string renamed)=>renamed;
    public static object ShapeContext(string family,Scene? scene=null)=>new{
        family,role=family is "hemisphere" or "cone_hemisphere"?"contains_hemisphere":family=="half_cone"?"half_cone":"see_family_and_geometry",
        fraction=family is "hemisphere" or "cone_hemisphere" or "half_cone"?(double?).5:null,
        source="generator_metadata_for_review_only",included_in_model_input=false,
        limitation="Hemisphere identity is explicit in image_cdl via the project-extension Hemisphere(A). This audit metadata is not an additional model input. Other partial-solid conventions are unchanged."
    };
}
