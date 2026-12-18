using HilbertAligned;
using HilbertText;

namespace HilbertFull;

public static class PartialSolidChecks
{
    public static void Run()
    {
        foreach(string kind in new[]{"HalfCylinder","QuarterCylinder","ThreeQuarterCylinder","HalfCone"}){
            string parent=kind=="HalfCone"?"Cone":"Cylinder";
            string height=kind=="HalfCone"?"HeightOfCone":"HeightOfCylinder";
            Dictionary<string,string[]> input=new(){
                ["construction_cdl"]=["Cocircular(O)","Cocircular(P)","Shape(OP,PO)"],
                ["text_cdl"]=[$"{parent}(O,P)","Equal(DiameterOfCircle(O),6)"],
                ["image_cdl"]=[$"{parent}(O,P)",$"{kind}(O,P)",
                    $"{parent}(A,B)","Equal(RadiusOfCircle(O),3)",$"Equal({height}(O,P),4)"]};
            if(parent=="Cylinder")input["image_cdl"]=input["image_cdl"].Append(" Cylinder ( P , O ) ").ToArray();
            else input["image_cdl"]=input["image_cdl"].Append("Equal(BusbarOfCone(O,P),5)").ToArray();
            var target=RepairContract.Target(input);
            var clauses=target.Values.SelectMany(x=>x).ToArray();
            if(clauses.Contains($"{parent}(O,P)")||clauses.Contains(" Cylinder ( P , O ) "))
                throw new Exception("Redundant full solid remains: "+kind);
            if(!target["image_cdl"].Contains($"{kind}(O,P)")||!clauses.Contains($"{parent}(A,B)")||
                !clauses.Contains("Equal(DiameterOfCircle(O),6)")||!clauses.Contains("Equal(RadiusOfCircle(O),3)")||
                !clauses.Contains($"Equal({height}(O,P),4)")||
                kind=="HalfCone"&&!clauses.Contains("Equal(BusbarOfCone(O,P),5)"))
                throw new Exception("Partial-solid export lost attributes or an unrelated complete solid: "+kind);
            if(!input["image_cdl"].Contains($"{parent}(O,P)"))throw new Exception("Export mutated its input");
            var twice=RepairContract.Target(target);
            if(target.Any(p=>!p.Value.SequenceEqual(twice[p.Key])))throw new Exception("Partial-solid export is not idempotent");

            var scene=new Scene();scene.Fact($"{parent}(O,P)");scene.Fact($"{kind}(O,P)");
            var sceneTarget=Program.Target(scene,new());
            if(!sceneTarget["image_cdl"].SequenceEqual(new[]{$"{kind}(O,P)"}))
                throw new Exception("Scene export still contains a full parent: "+kind);
        }
        foreach(string kind in new[]{"Cylinder","HalfCylinder","QuarterCylinder","ThreeQuarterCylinder"}){
            using var sample=new HilbertReviewedV11.Sample();sample.Cylinder("O","P",3,4,kind);
            if(!sample.Target["image_cdl"].SequenceEqual(new[]{$"{kind}(O,P)"}))
                throw new Exception("Cylinder recipe emits duplicate entities: "+kind);
        }
        Console.WriteLine("PASS: four standalone partial-solid exports, preserved dimensions and unrelated solids, input immutability, idempotence, scene and cylinder recipe exports. No dataset generated.");
    }
}
