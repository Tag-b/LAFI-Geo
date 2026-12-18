namespace HilbertFull;

public static class PolyhedralTopologyChecks
{
    static string Shape(string v)=>"Shape("+string.Join(',',Enumerable.Range(0,v.Length).Select(i=>$"{v[i]}{v[(i+1)%v.Length]}"))+")";
    static Dictionary<string,string[]> Target(string solid,params string[] faces)=>new(){
        ["construction_cdl"]=faces.Select(Shape).ToArray(),["text_cdl"]=[],["image_cdl"]=[solid]};
    static void Reject(Dictionary<string,string[]> target)
    {
        try{RepairContract.Target(target);}catch(InvalidDataException){return;}
        throw new Exception("Invalid vertex correspondence passed: "+string.Join(';',target["image_cdl"]));
    }
    public static void Run()
    {
        // Literal image-style reference, independent of the production face builder.
        string[] expected=["HGFE","DCBA","HGCD","GFBC","FEAB","EHDA"];
        if(!PolyhedralTopology.BoxFaces("HGFEDCBA").SequenceEqual(expected))throw new Exception("H-D/G-C/F-B/E-A correspondence changed");
        var original=Target("Cuboid(HGFEDCBA)",expected);RepairContract.Target(original);
        Reject(Target("Cuboid(HGFEABCD)",expected));
        Reject(Target("Cuboid(GFFCCBBG)",expected));
        Reject(Target("Cube(HGFEDCBA)",expected.Take(5).ToArray()));
        var repeated=Target("Cuboid(HGFEDCBA)",expected);repeated["construction_cdl"][0]="Shape(GF,FF,FC,CG)";Reject(repeated);
        var open=Target("Cuboid(HGFEDCBA)",expected);open["construction_cdl"][0]="Shape(HG,GF,FE,ED)";Reject(open);
        Reject(Target("RightTriangularPrism(ABC,DFE)","ABC","DEF","ABED","BCFE","CADF"));
        RepairContract.Target(Target("RightTriangularPrism(EDA,FCB)","EDA","FCB","EDCF","DABC","AEFB"));
        Reject(Target("RegularQuadrangularPyramid(ABCD,P)","ABCD","ABP","BCP","CDP"));
        RepairContract.Target(Target("RegularQuadrangularPyramid(DCBA,P)","ABCD","ABP","BCP","CDP","DAP"));
        // Two actual cuboids require cross-object constraints, but no equality
        // already implied by their axes or by an earlier explicit constraint.
        var tee=Target("Cuboid(IJKLMNOP)",PolyhedralTopology.BoxFaces("IJKLMNOP"));
        tee["construction_cdl"]=tee["construction_cdl"].Concat(PolyhedralTopology.BoxFaces("ABCDEFGH").Select(Shape)).ToArray();
        tee["image_cdl"]=["Cuboid(IJKLMNOP)","Cuboid(ABCDEFGH)",
            "Equal(LengthOfLine(AM),LengthOfLine(NB))",
            "Equal(LengthOfLine(AM),LengthOfLine(AE))",
            "Equal(LengthOfLine(MI),LengthOfLine(AE))",
            "Equal(LengthOfLine(IJ),LengthOfLine(AE))",
            "Equal(LengthOfLine(JN),LengthOfLine(AE))",
            "Equal(LengthOfLine(NB),LengthOfLine(AE))"];
        tee["text_cdl"]=["Equal(LengthOfLine(AM),LengthOfLine(NB))"];
        var reduced=RepairContract.Target(tee);
        if(reduced["image_cdl"].Count(c=>c.StartsWith("Equal("))!=4||reduced["text_cdl"].Length!=0)
            throw new Exception("Cross-object edge reduction lost independent facts or retained transitive duplicates");
        var twice=RepairContract.Target(reduced);
        if(reduced.Any(p=>!p.Value.SequenceEqual(twice[p.Key])))throw new Exception("Equality reduction is not idempotent");
        // A global renaming must preserve topology, regardless of alphabet order.
        var rng=new Random(202610221);
        for(int i=0;i<128;i++){
            string letters=new("ABCDEFGHIJKLMNOPQRSTUVWXYZ".OrderBy(_=>rng.Next()).Take(8).ToArray());
            string Rename(string s)=>new(s.Select(c=>c is >= 'A' and <= 'H'?letters[c-'A']:c).ToArray());
            var target=original.ToDictionary(p=>p.Key,p=>p.Value.Select(c=>System.Text.RegularExpressions.Regex.Replace(c,@"\b[A-Z]+\b",m=>Rename(m.Value))).ToArray());
            RepairContract.Target(target);
            // Paired rotations and paired reversals of the bases describe the same box.
            string v=Rename("HGFEDCBA"),lo=v[..4],hi=v[4..];
            foreach(bool reverse in new[]{false,true})for(int shift=0;shift<4;shift++){
                string Order(string s){if(reverse)s=new(s.Reverse().ToArray());return s[shift..]+s[..shift];}
                target["image_cdl"]=[$"Cuboid({Order(lo)}{Order(hi)})"];RepairContract.Target(target);
            }
        }
        Console.WriteLine("PASS: box/prism/pyramid correspondence; repeated/open/missing/twisted faces rejected; 128 arbitrary labelings with paired rotations and reversals.");
    }
}
