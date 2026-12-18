using HilbertNets;
using HilbertAligned;
namespace HilbertFull;

public static class NetAdapter
{
    public static readonly Family[] Catalog=HilbertNets.Templates.Variants.Select(v=>new Family("process_"+v,"process",[])).ToArray();
    public static Sample Create(string family,int index,int seed,Random rng,Dictionary<string,string> display)
    {
        string v=family[8..];var sample=HilbertNets.Templates.Make(v,index,seed);
        sample.layout=sample.parts_for_audit_only.Count==2&&rng.Next(2)==0?"vertical":"horizontal";
        sample.ellipse_ratio=.22+rng.NextDouble()*.12;sample.font_size=rng.Next(21,25);
        sample.display_names=display;
        var text=sample.target_cdl["text_cdl"];
        string[] prose;
        if(v=="cylinder_unfold")prose=[rng.Next(2)==0?
            "Unfold the whole lateral surface of cylinder PQ into rectangle ABCD without stretching.":
            "Rectangle ABCD is obtained by flattening the entire curved surface of cylinder PQ.",
            "Edge AB follows the base circumference; BC follows the cylinder height."];
        else if(v.StartsWith("rectangle_roll"))
        {
            bool bc=v.EndsWith("bc");prose=[$"Roll rectangle ABCD into cylinder PQ without stretching or overlap, joining edges {(bc?"AB and DC":"AD and BC")}.",
                $"The base rim follows {(bc?"BC":"AB")}; the height follows {(bc?"AB":"BC")}."];
        }
        else if(v is "cone_unfold" or "sector_roll_cone")prose=[v=="cone_unfold"?
            "Unfold the complete lateral surface of cone PQ into sector OAB without stretching.":
            "Join OA and OB to roll the whole sector OAB into cone PQ without stretching or overlap.",
            "OA is the cone slant height; the marked counterclockwise arc OAB forms its base rim."];
        else
        {
            bool height=v.EndsWith("height");prose=[$"Cut the whole lateral sheets of cylinders AB and CD along generators and join them {(height?"in the height direction":"side by side")} without stretching or overlap.",
                $"The sheets have equal {(height?"widths":"heights")}; {(height?"heights add and circumference stays fixed":"circumferences add and height stays fixed")}.",
                "Roll the joined rectangle IJKL into cylinder MN; IJ follows the base rim and JK its height."];
            // Independent order variation of the two input panels, without changing process direction.
            sample.swap_inputs=rng.Next(2)==0;
        }
        sample.prose_for_audit_only.Clear();
        // One or more clauses bind to each compact process sentence. The complete process
        // entails area preservation; no evaluated output dimension is added.
        int[][] groups=v.StartsWith("cylinder_join")?[[0,1,9],[3,7,8],[2,4,5,6]]:
            v is "cone_unfold" or "sector_roll_cone"?[[0,1],[2,3]]:[[0,1,2],[3,4]];
        for(int i=0;i<prose.Length;i++)
        {
            sample.prose_for_audit_only.Add(new(prose[i],groups[i].Select(k=>text[k]).ToList()));
        }
        sample.target_cdl["text_cdl"]=sample.prose_for_audit_only.SelectMany(p=>p.cdl).ToList();
        return sample;
    }
}
