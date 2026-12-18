using HilbertAligned;
using HilbertText;
using System.Text.Json;

namespace HilbertFull;

/// <summary>Opt-in v20 allocation: equal template quotas in every split.</summary>
public static class BalancedDatasetPolicy
{
    public const string Version="uniform-templates-v20-20261025";

    public static Family[] Schedule(Family[] catalog,int count,int seed,Dictionary<string,int>? previousCounts=null)
    {
        if(catalog.Length==0||catalog.Select(f=>f.Id).Distinct().Count()!=catalog.Length)
            throw new ArgumentException("A nonempty, unique template catalog is required");
        if(count<catalog.Length)throw new ArgumentException("Every split must cover every template");
        var rng=new Random(seed);
        var order=catalog.OrderBy(f=>f.Id,StringComparer.Ordinal).ToArray();
        Shuffle(order,rng);
        // Give remainder slots first to templates with fewer earlier samples.
        // This keeps both individual splits and the whole release within one.
        order=order.OrderBy(f=>previousCounts?.GetValueOrDefault(f.Id)??0).ToArray();
        var result=Enumerable.Range(0,count).Select(i=>order[i%order.Length]).ToArray();
        Shuffle(result,rng);
        return result;
    }

    static void Shuffle<T>(T[] values,Random rng)
    {
        for(int i=values.Length-1;i>0;i--){int j=rng.Next(i+1);(values[i],values[j])=(values[j],values[i]);}
    }

    public static int? VariantCount(string family)=>DatasetV15Policy.Focused.Contains(family)?FocusedV13.AnnotationVariantCount(family):
        PlaneConfigurations.IsFamily(family)?PlaneConfigurations.VariantCount:
        ThreeViews.HasRadialVariants(family)?ThreeViews.RadialVariantCount:null;

    public static int? Variant(string family,int accepted)=>VariantCount(family) is int n?accepted%n:null;

    public static bool[] LanguageSchedule(Family[] families,int seed,Dictionary<string,int> previousCounts)
    {
        var rng=new Random(seed);
        var counts=new Dictionary<string,int>(previousCounts);
        var variants=families.Select(f=>{
            int accepted=counts.GetValueOrDefault(f.Id);counts[f.Id]=accepted+1;
            return Variant(f.Id,accepted);
        }).ToArray();
        var result=families.Select(f=>DatasetV15Policy.RequiresLanguage(f.Id)).ToArray();
        int wanted=(int)Math.Round(families.Length*.3,MidpointRounding.AwayFromZero),used=result.Count(x=>x);
        if(used>wanted)throw new InvalidDataException("Mandatory language exceeds the 30% quota");
        var buckets=Enumerable.Range(0,families.Length).Where(i=>!result[i]&&DatasetV15Policy.AllowsLanguage(families[i].Id)&&
                // These recipes express prose only in odd annotation variants.
                (families[i].Id!="two_spheres_cylinder"||variants[i]%2==1))
            .GroupBy(i=>families[i].Id).Select(g=>new Queue<int>(g.OrderBy(_=>rng.Next())))
            .OrderBy(_=>rng.Next()).ToArray();
        while(used<wanted){
            bool progress=false;
            foreach(var bucket in buckets)if(used<wanted&&bucket.Count>0){result[bucket.Dequeue()]=true;used++;progress=true;}
            if(!progress)throw new InvalidDataException("Insufficient eligible visible-language slots");
        }
        return result;
    }

    public static void RunChecks()
    {
        var catalog=FullProgram.Catalog;
        var previous=new Dictionary<string,int>();
        foreach(var (split,count) in new[]{("train",5000),("validation",500),("test",500)}){
            var plan=Schedule(catalog,count,2026102501+previous.Values.Sum(),previous);
            var repeated=Schedule(catalog,count,2026102501+previous.Values.Sum(),previous);
            if(!plan.Select(f=>f.Id).SequenceEqual(repeated.Select(f=>f.Id)))throw new Exception("Nondeterministic uniform allocation");
            var quotas=plan.GroupBy(f=>f.Id).ToDictionary(g=>g.Key,g=>g.Count());
            if(quotas.Count!=catalog.Length||quotas.Values.Max()-quotas.Values.Min()>1)throw new Exception("Template imbalance");
            var language=LanguageSchedule(plan,2026102502,previous);
            if(language.Count(x=>x)!=(int)Math.Round(count*.3,MidpointRounding.AwayFromZero))throw new Exception("Language imbalance");
            foreach(var family in catalog){
                int n=VariantCount(family.Id)??1;
                var variants=Enumerable.Range(previous.GetValueOrDefault(family.Id),quotas[family.Id]).GroupBy(i=>i%n).ToDictionary(g=>g.Key,g=>g.Count());
                var all=Enumerable.Range(0,n).Select(v=>variants.GetValueOrDefault(v)).ToArray();
                if(all.Max()-all.Min()>1)throw new Exception("Annotation variant imbalance");
                previous[family.Id]=previous.GetValueOrDefault(family.Id)+quotas[family.Id];
            }
            Console.WriteLine(JsonSerializer.Serialize(new{status="PASS",split,count,families=catalog.Length,min=quotas.Values.Min(),max=quotas.Values.Max(),language=language.Count(x=>x)}));
        }
        if(previous.Values.Max()-previous.Values.Min()>1)throw new Exception("Whole-release template imbalance");
        try{Schedule(catalog,catalog.Length-1,1);throw new Exception("Missing family coverage accepted");}
        catch(ArgumentException){}
        var coplanarPng=new[]{new HashSet<string>(),new HashSet<string>()};
        for(int i=0;i<240;i++){
            var item=FocusedV13.CreateForFull("coplanar_segments",new Random(2026102503+i),false,false,new(),i%4);
            bool marked=i%2==1;
            if(item.Target["image_cdl"].Contains("Equal(LengthOfLine(AB),LengthOfLine(CD))")!=marked)
                throw new Exception("Coplanarity inferred equality or omitted a visible equality mark");
            coplanarPng[i%2].Add(Program.Hash(item.Png));
        }
        if(coplanarPng.Any(s=>s.Count<70))throw new Exception("Insufficient distinct coplanar-segment drawings");
        Console.WriteLine(JsonSerializer.Serialize(new{status="PASS",coplanar_checked=240,distinct_unmarked=coplanarPng[0].Count,distinct_marked=coplanarPng[1].Count}));
    }
}
