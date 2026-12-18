using System.Text.RegularExpressions;

namespace HilbertFull;

/// <summary>Boundary order and vertex correspondence, independent of letter order.</summary>
public static class PolyhedralTopology
{
    public static string Cycle(string s)=>new[]{s,new string(s.Reverse().ToArray())}
        .SelectMany(t=>Enumerable.Range(0,t.Length).Select(i=>t[i..]+t[..i])).Min(StringComparer.Ordinal)!;
    static void Distinct(string s,int count)
    {
        if(s.Length!=count||!Regex.IsMatch(s,"^[A-Z]+$")||s.Distinct().Count()!=count)
            throw new InvalidDataException("Invalid or repeated solid vertices: "+s);
    }
    public static string[] BoxFaces(string v)
    {
        Distinct(v,8);return PrismFaces(v[..4],v[4..]);
    }
    public static string[] PrismFaces(string front,string back)
    {
        if(front.Length<3||front.Length!=back.Length)throw new InvalidDataException("Prism bases must have matching vertex counts");
        Distinct(front+back,2*front.Length);
        return new[]{front,back}.Concat(Enumerable.Range(0,front.Length)
            .Select(i=>$"{front[i]}{front[(i+1)%front.Length]}{back[(i+1)%back.Length]}{back[i]}")).ToArray();
    }
    public static string[] PyramidFaces(string basis,string apex)
    {
        if(basis.Length<3||apex.Length!=1)throw new InvalidDataException("Invalid pyramid base or apex");
        Distinct(basis+apex,basis.Length+1);
        return new[]{basis}.Concat(Enumerable.Range(0,basis.Length).Select(i=>$"{basis[i]}{basis[(i+1)%basis.Length]}{apex}")).ToArray();
    }

    public static void CheckTarget(Dictionary<string,string[]> target)
    {
        var faces=new HashSet<string>();var planes=new Dictionary<string,HashSet<char>>();
        foreach(string raw in target["construction_cdl"]){
            string c=Regex.Replace(raw,@"\s+","");
            var plane=Regex.Match(c,@"^Coplanar\(([A-Z]),([A-Z]+)\)$");
            if(plane.Success){string n=plane.Groups[1].Value;if(!planes.ContainsKey(n))planes[n]=[];planes[n].UnionWith(plane.Groups[2].Value);}
            if(!c.StartsWith("Shape("))continue;
            var m=Regex.Match(c,@"^Shape\(([A-Z,]+)\)$");
            if(!m.Success)throw new InvalidDataException("Invalid Shape boundary: "+raw);
            string[] e=m.Groups[1].Value.Split(',');
            if(e.Length<2||e.Any(x=>x.Length!=2||x[0]==x[1])||e.Where((x,i)=>x[1]!=e[(i+1)%e.Length][0]).Any())
                throw new InvalidDataException("Open or degenerate Shape boundary: "+raw);
            string v=new(e.Select(x=>x[0]).ToArray());Distinct(v,e.Length);
            if(e.Length>=3)faces.Add(Cycle(v));
        }
        foreach(string raw in target["text_cdl"].Concat(target["image_cdl"])){
            var m=Regex.Match(Regex.Replace(raw,@"\s+",""),@"^(Cube|Cuboid|RightTriangularPrism|TriangularPrism|RightQuadrangularPrism|RegularQuadrangularPyramid|Prism)\(([A-Z,]+)\)$");
            if(!m.Success)continue;
            string kind=m.Groups[1].Value;string[] args=m.Groups[2].Value.Split(',');string[] expected;
            if(kind is "Cube" or "Cuboid"){
                if(args.Length!=1)throw new InvalidDataException("Invalid box arguments");
                expected=BoxFaces(args[0]);
            }else if(kind=="RegularQuadrangularPyramid"){
                if(args.Length!=2||args[0].Length!=4)throw new InvalidDataException("Invalid pyramid arguments");
                expected=PyramidFaces(args[0],args[1]);
            }else if(kind=="Prism"){
                if(args.Length!=2||args.Any(a=>!planes.ContainsKey(a)))throw new InvalidDataException("Prism needs two base planes");
                var bases=args.Select(a=>faces.Where(f=>f.All(planes[a].Contains)).OrderByDescending(f=>f.Length).FirstOrDefault()).ToArray();
                if(bases.Any(b=>b is null)||bases[0]!.Length!=bases[1]!.Length||bases[0]!.Intersect(bases[1]!).Any())
                    throw new InvalidDataException("Prism needs two disjoint base boundaries");
                var vertices=(bases[0]!+bases[1]!).ToHashSet();var shell=faces.Where(f=>f.All(vertices.Contains)).ToArray();
                var edges=shell.SelectMany(f=>Enumerable.Range(0,f.Length).Select(i=>new string(new[]{f[i],f[(i+1)%f.Length]}.Order().ToArray())))
                    .GroupBy(e=>e).ToArray();
                if(shell.Length!=bases[0]!.Length+2||edges.Any(g=>g.Count()!=2))
                    throw new InvalidDataException("Prism faces do not form a closed corresponding boundary");
                continue;
            }else{
                int n=kind=="RightQuadrangularPrism"?4:3;
                if(args.Length!=2||args.Any(a=>a.Length!=n))throw new InvalidDataException("Invalid prism arguments");
                expected=PrismFaces(args[0],args[1]);
            }
            var missing=expected.Where(f=>!faces.Contains(Cycle(f))).ToArray();
            if(missing.Length>0)throw new InvalidDataException(kind+" vertex correspondence disagrees with required faces: "+string.Join(',',missing));
        }
    }
}
