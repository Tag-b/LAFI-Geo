using System.Text;
using System.Text.Json;
using System.Net;

namespace HilbertFull;

public static partial class FocusedV13
{
    // Render/check only this recipe in memory. Optional output is a small
    // visual review, with no manifest, train split or training exports.
    public static void CheckCuboidInvertedPyramid(string[] args)
    {
        var previews=new Dictionary<int,(byte[] Png,Dictionary<string,string[]> Target)>();
        int checkedCount=0;
        foreach(int k in Enumerable.Range(0,4))foreach(bool language in new[]{false,true})foreach(int i in Enumerable.Range(0,10)){
            using var b=MakeCompletion(CuboidInvertedPyramidFamily,k,20261024+i*101+k*1009,language);
            var target=RepairContract.Target(b.S.Target.ToDictionary(p=>p.Key,p=>p.Value.ToArray()));
            DatasetV15Policy.CheckStructure(target);
            var construction=target["construction_cdl"];var image=target["image_cdl"];
            string[] faces=PolyhedralTopology.BoxFaces("ABCDEFGH").Concat(["EFP","FGP","GHP","HEP"]).ToArray();
            foreach(string face in faces){
                string clause="Shape("+string.Join(',',Enumerable.Range(0,face.Length).Select(j=>$"{face[j]}{face[(j+1)%face.Length]}"))+")";
                if(construction.Count(c=>c==clause)!=1)throw new Exception("Missing or repeated shared-frame/pyramid face: "+face);
            }
            if(construction.Count(c=>c.StartsWith("Shape(")&&c.Count(x=>x==',')>=2)!=10)
                throw new Exception("The frame and pyramid need ten distinct faces");
            if(!image.Contains("Cuboid(ABCDEFGH)")||!image.Contains("Rectangle(EFGH)")||
                !image.Contains("PerpendicularBetweenLine(PM,BC)")||!construction.Contains("Collinear(BMC)")||
                !construction.Contains("Coplanar(U,ABCDP)"))throw new Exception("Pyramid frame incidence or right angle missing");
            if(target.Values.SelectMany(x=>x).Any(c=>c.Contains("RegularQuadrangularPyramid")||c.StartsWith("Cube(")||
                c.Contains("IsMidpoint")||c.Contains("VolumeOf")||c.Contains("Div(")||c.Contains("Answer")))
                throw new Exception("Unmarked regularity, midpoint or solving condition leaked into target");
            var p=b.Points["P"];var m=b.Points["M"];var c0=b.Points["C"];
            if(p.Z!=0||p.X<=0||p.X>=c0.X||p.Y<=0||p.Y>=c0.Y||m.X!=c0.X||m.Y!=p.Y||m.Z!=0)
                throw new Exception("Apex/foot are not on the expected bottom face and edge");
            if(Math.Abs((m.X-p.X)*(c0.X-b.Points["B"].X)+(m.Y-p.Y)*(c0.Y-b.Points["B"].Y))>1e-8)
                throw new Exception("Drawn PM/BC right angle contradicts physical geometry");
            if(c0.X==c0.Y)throw new Exception("Rectangular-base recipe unexpectedly became square");
            if((target["text_cdl"].Length>0)!=language||b.Prose.Count!=(language?1:0))
                throw new Exception("Printed prose and text_cdl disagree");
            foreach(var (edge,value) in new[]{("AB",c0.X),("BC",c0.Y),("CG",b.Points["G"].Z)}){
                string section=edge=="AB"&&language?"text_cdl":"image_cdl";
                string expected=$"Equal(LengthOfLine({edge}),{(edge=="CG"&&k==2?"h":F(value))})";
                if(!target[section].Contains(expected))throw new Exception("Dimension is bound to the wrong span or source: "+edge);
            }
            if(k==2&&b.Variables["h"]!=b.Points["G"].Z)throw new Exception("Symbol h does not represent vertical height");
            if((k==1&&b.VisibleNames.Count!=10)||(k!=1&&b.VisibleNames.Count!=0))throw new Exception("Visible-name variant mismatch");
            byte[] png=b.S.D.Finish();
            if(png.Length==0)throw new Exception("Empty rendered template");
            if(!language&&i==0)previews[k]=(png,target);
            checkedCount++;
        }
        if(!FullProgram.Catalog.Any(f=>f.Id==CuboidInvertedPyramidFamily)||
            !DatasetV15Policy.Composition.Contains(CuboidInvertedPyramidFamily))throw new Exception("Template is not registered");
        foreach(int count in new[]{4000,5000,6000}){
            var schedule=DatasetV15Policy.Schedule(FullProgram.Catalog,count,"train",20261024);
            int quota=schedule.Count(f=>f.Id==CuboidInvertedPyramidFamily);
            if(quota<4||schedule.Length!=count)throw new Exception("Template is not included in future schedules");
            var variants=Enumerable.Range(0,quota).GroupBy(i=>BalancedAnnotationVariant(CuboidInvertedPyramidFamily,i)).ToArray();
            if(variants.Length!=4||variants.Max(g=>g.Count())-variants.Min(g=>g.Count())>1)
                throw new Exception("Pyramid annotation variants are not balanced");
        }
        string? preview=null;int at=Array.IndexOf(args,"--preview-output");
        if(at>=0){
            if(at+1>=args.Length)throw new ArgumentException("--preview-output needs a new directory");
            preview=Path.GetFullPath(args[at+1]);
            if(Directory.Exists(preview)&&Directory.EnumerateFileSystemEntries(preview).Any())throw new IOException("Refusing a nonempty preview directory");
            Directory.CreateDirectory(preview);
            string[] titles=["数字尺寸与底面直角","顶点字母与虚线框架","符号高度 h","偏置顶点与虚线框架"];
            var html=new StringBuilder("<!doctype html><html lang=zh-CN><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'><title>长方体内倒置矩形底棱锥模板</title><style>body{font:16px system-ui;margin:24px;background:#f3f4f6;color:#17202b}main{max-width:1200px;margin:auto}.grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(420px,1fr));gap:20px}article{background:white;padding:18px;border-radius:10px}img{width:100%;height:auto}pre{white-space:pre-wrap;overflow-wrap:anywhere;font:13px monospace}@media(max-width:500px){.grid{grid-template-columns:1fr}body{margin:12px}}</style><main><h1>长方体内倒置矩形底棱锥</h1><p>上面 EFGH 是棱锥的矩形底面，P 在下面 ABCD 内；PM 垂直 BC。保留长、宽、高的标注，不补充中心、中点或体积公式。</p><div class=grid>");
            foreach(var (k,sample) in previews){
                string stem=$"variant_{k}";
                File.WriteAllBytes(Path.Combine(preview,stem+".png"),sample.Png);
                string cdl=JsonSerializer.Serialize(sample.Target,new JsonSerializerOptions{WriteIndented=true});
                File.WriteAllText(Path.Combine(preview,stem+".json"),cdl,new UTF8Encoding(false));
                html.Append($"<article><h2>{titles[k]}</h2><img alt='{titles[k]}' src='{stem}.png'><details><summary>查看 CDL 标注</summary><pre>{WebUtility.HtmlEncode(cdl)}</pre></details></article>");
            }
            html.Append("</div></main></html>");
            File.WriteAllText(Path.Combine(preview,"index.html"),html.ToString(),new UTF8Encoding(false));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{status="PASS",family=CuboidInvertedPyramidFamily,
            checked_scenes=checkedCount,variants=4,language_modes=2,schedule_counts=new[]{4000,5000,6000},
            dataset_generated=false,preview_directory=preview}));
    }
}
