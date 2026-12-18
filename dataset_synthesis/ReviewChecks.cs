using HilbertAligned;

public static class ReviewChecks
{
    public static void Run()
    {
        var contained=new Scene{ViewYaw=-.6,ViewElevation=.4};
        Templates.Cylinder(contained,"A","B",6,9,new(0,0,0));Templates.Cone(contained,"C","D",6,9,new(0,0,0));
        var aliases=ReviewPolicy.Normalize(contained);
        if(contained.Points.Count!=2||aliases.GetValueOrDefault("C")!="A"||aliases.GetValueOrDefault("D")!="B")throw new Exception("Equal shared centres were not unified");
        var concentric=new Scene{ViewYaw=-.6,ViewElevation=.4};
        Templates.Cylinder(concentric,"A","B",12,3.5,new(0,0,0));Templates.Cylinder(concentric,"C","D",6.6,7.75,new(0,0,3.5));
        if(ReviewPolicy.Normalize(concentric).Count!=0||concentric.Points.Count!=4)throw new Exception("Different-radius circle identifiers were collapsed");
        int nets=0,cubes=0;
        foreach(string family in new[]{"cube_net","cuboid_net","triple_cubes"})for(int i=0;i<40;i++)
        {
            var scene=HilbertFull.ExtendedTemplates.Create(family,new Random(20261019+i),-.6,.4);
            ReviewPolicy.Normalize(scene);
            foreach(var solid in scene.Solids.Where(s=>s.Type is "Cube" or "Cuboid"))
                if(solid.Names[0].Length!=8||solid.Names[0].Distinct().Count()!=8)throw new Exception("Shared-vertex rewrite damaged a cube's eight distinct vertices");
            if(family.EndsWith("_net"))
            {
                if(scene.ReviewNetEdges.Count!=2||scene.ReviewNetVertices.Values.Distinct().Count()!=8)throw new Exception("Net fold mapping incomplete");
                foreach(var pair in scene.ReviewNetEdges)
                {
                    double left=(scene.P(pair.NetEdge[0].ToString())-scene.P(pair.NetEdge[1].ToString())).Norm;
                    double right=(scene.P(pair.SolidEdge[0].ToString())-scene.P(pair.SolidEdge[1].ToString())).Norm;
                    if(Math.Abs(left-right)>1e-7)throw new Exception("Net edge correspondence has different lengths");
                }
                nets++;
            }
            else cubes++;
        }
        Console.WriteLine($"PASS: shared-centre distinction, {nets} independently sampled folded nets, {cubes} triple-cube shared-vertex rewrites.");
        RepairChecks.Run();
    }
}
