using System.Text.Json;
namespace HilbertFull;
public static class DatasetScheduleChecks
{
    public static void Run()
    {
        var catalog=FullProgram.Catalog;
        foreach(int count in new[]{4000,5000,6000}){
            var a=DatasetV15Policy.Schedule(catalog,count,"train",2026102118);
            var b=DatasetV15Policy.Schedule(catalog,count,"train",2026102118);
            if(a.Length!=count||a.Select(f=>f.Id).Distinct().Count()!=catalog.Length)throw new Exception("Count or family coverage mismatch");
            if(!a.Select(f=>f.Id).SequenceEqual(b.Select(f=>f.Id)))throw new Exception("Non-deterministic schedule");
            var counts=a.GroupBy(f=>f.Id).ToDictionary(g=>g.Key,g=>g.Count());
            if(counts["half_cylinder_diameter"]<=counts["right_triangular_prism"]||counts["water_reorientation"]<=counts["right_triangular_prism"])throw new Exception("Focused allocation lost");
            var radial=Enumerable.Range(0,counts["three_view_cylinder"]).GroupBy(i=>i%HilbertText.ThreeViews.CylinderRadialVariantCount)
                .ToDictionary(g=>HilbertText.ThreeViews.CylinderRadialVariantName(g.Key),g=>g.Count());
            if(radial.Count!=6||radial.Values.Max()-radial.Values.Min()>1)throw new Exception("Radial-layout coverage mismatch");
            var roundRadial=HilbertText.ThreeViews.RadialFamilies.ToDictionary(f=>f,f=>
                Enumerable.Range(0,counts[f]).GroupBy(i=>HilbertText.ThreeViews.BalancedRadialVariant(f,i)!.Value)
                .ToDictionary(g=>HilbertText.ThreeViews.CylinderRadialVariantName(g.Key),g=>g.Count()));
            if(roundRadial.Values.Any(v=>v.Count!=6||v.Values.Max()-v.Values.Min()>1))throw new Exception("Round-solid orthographic radius/diameter coverage mismatch");
            var half=new[]{"half_cylinder_diameter","half_cylinder_radius"}.ToDictionary(f=>f,f=>
                Enumerable.Range(0,counts[f]).GroupBy(i=>i%FocusedV13.HalfCylinderVariantCount)
                    .ToDictionary(g=>FocusedV13.HalfCylinderVariantName(g.Key),g=>g.Count()));
            if(half.Values.Any(v=>v.Count!=8||v.Values.Max()-v.Values.Min()>1))throw new Exception("Half-cylinder variant coverage mismatch");
            var sparse=Enumerable.Range(0,counts[FocusedV13.SparseSphereCylinderFamily]).GroupBy(i=>i%FocusedV13.SparseSphereCylinderVariantCount)
                .ToDictionary(g=>FocusedV13.SparseSphereCylinderVariantName(g.Key),g=>g.Count());
            if(sparse.Count!=8||sparse.Values.Max()-sparse.Values.Min()>1)throw new Exception("Sparse sphere-cylinder variant coverage mismatch");
            var oblique=Enumerable.Range(0,counts[FocusedV13.ObliqueCylinderFamily]).GroupBy(i=>i%FocusedV13.ObliqueCylinderVariantCount)
                .ToDictionary(g=>FocusedV13.ObliqueCylinderVariantName(g.Key),g=>g.Count());
            if(oblique.Count!=8||oblique.Values.Max()-oblique.Values.Min()>1)throw new Exception("Oblique-cylinder variant coverage mismatch");
            var three=Enumerable.Range(0,counts[FocusedV13.ThreeCylinderDimensionFamily]).GroupBy(i=>i%FocusedV13.ThreeCylinderDimensionVariantCount)
                .ToDictionary(g=>FocusedV13.ThreeCylinderDimensionVariantName(g.Key),g=>g.Count());
            if(three.Count!=8||three.Values.Max()-three.Values.Min()>1)throw new Exception("Three-cylinder radial/diameter variant coverage mismatch");
            var boxes=Enumerable.Range(0,counts[FocusedV13.NamedBoxFamily]).GroupBy(i=>FocusedV13.BalancedAnnotationVariant(FocusedV13.NamedBoxFamily,i)!.Value)
                .ToDictionary(g=>FocusedV13.NamedBoxVariantName(g.Key),g=>g.Count());
            if(boxes.Count!=8||boxes.Values.Max()-boxes.Values.Min()>1)throw new Exception("Named box correspondence variant coverage mismatch");
            var planes=HilbertAligned.PlaneConfigurations.Families.ToDictionary(f=>f,f=>
                Enumerable.Range(0,counts[f]).GroupBy(i=>i%HilbertAligned.PlaneConfigurations.VariantCount)
                    .ToDictionary(g=>HilbertAligned.PlaneConfigurations.VariantName(g.Key),g=>g.Count()));
            if(planes.Values.Any(v=>v.Count!=8||v.Values.Max()-v.Values.Min()>1))throw new Exception("Independent plane variant coverage mismatch");
            Console.WriteLine(JsonSerializer.Serialize(new{status="PASS",count,plane_variants=planes}));
            Console.WriteLine(JsonSerializer.Serialize(new{status="PASS",count,families=catalog.Length,counts,cylinder_radial_variants=radial,round_orthographic_variants=roundRadial,half_cylinder_variants=half,sparse_sphere_cylinder_variants=sparse,oblique_cylinder_variants=oblique,three_cylinder_dimension_variants=three,named_box_variants=boxes}));
        }
    }
}
