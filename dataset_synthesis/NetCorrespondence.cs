using HilbertAligned;

public record ReviewNetEdge(string NetEdge,string SolidEdge);

public static class NetCorrespondence
{
    record Face(string Names,double Left,double Right,double Bottom,double Top);
    record Frame(V Origin,V U,V W);
    static V Cross(V a,V b)=>new(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);

    public static void Apply(Scene scene)
    {
        if(scene.ReviewNetEdges.Count>0)return;
        var panels=scene.Solids.Where(s=>s.Type=="BoxNet").ToArray();
        var body=scene.Solids.FirstOrDefault(s=>s.Type is "Cube" or "Cuboid");
        if(panels.Length!=6||body is null)return;
        var faces=panels.Select(s=>{
            string names=s.Names[0];var points=names.Select(c=>scene.P(c.ToString())).ToArray();
            return new Face(names,points.Min(p=>p.X),points.Max(p=>p.X),points.Min(p=>p.Y),points.Max(p=>p.Y));
        }).ToArray();
        var frames=new Dictionary<int,Frame>{{0,new(scene.P(body.Names[0][0].ToString()),new(1,0,0),new(0,0,1))}};
        var queue=new Queue<int>();queue.Enqueue(0);
        V At(int index,string name)
        {
            var p=scene.P(name);var f=faces[index];var frame=frames[index];
            return frame.Origin+frame.U*(p.X-f.Left)+frame.W*(p.Y-f.Bottom);
        }
        while(queue.Count>0)
        {
            int i=queue.Dequeue();var a=faces[i];var frame=frames[i];V normal=Cross(frame.U,frame.W);
            for(int j=0;j<faces.Length;j++)
            {
                if(frames.ContainsKey(j))continue;
                var common=a.Names.Intersect(faces[j].Names).ToArray();if(common.Length!=2)continue;
                var b=faces[j];V u,w;
                if(Math.Abs(a.Right-b.Left)<1e-7){u=normal*(-1);w=frame.W;}
                else if(Math.Abs(a.Left-b.Right)<1e-7){u=normal;w=frame.W;}
                else if(Math.Abs(a.Top-b.Bottom)<1e-7){u=frame.U;w=normal*(-1);}
                else if(Math.Abs(a.Bottom-b.Top)<1e-7){u=frame.U;w=normal;}
                else throw new InvalidDataException("Box net panels do not share a full axis-aligned edge");
                string anchor=common[0].ToString();var p=scene.P(anchor);
                frames[j]=new(At(i,anchor)-u*(p.X-b.Left)-w*(p.Y-b.Bottom),u,w);queue.Enqueue(j);
            }
        }
        if(frames.Count!=6)throw new InvalidDataException("Box net is disconnected");
        var folded=new Dictionary<string,V>();
        for(int i=0;i<faces.Length;i++)foreach(char ch in faces[i].Names)
        {
            string name=ch.ToString();var position=At(i,name);
            if(folded.TryGetValue(name,out var old)&&(old-position).Norm>1e-6)throw new InvalidDataException("Inconsistent folded vertex");
            folded[name]=position;
        }
        var vertexMap=new Dictionary<string,string>();
        foreach(var (name,position) in folded)
        {
            var candidates=body.Names[0].Select(c=>c.ToString()).Where(n=>(scene.P(n)-position).Norm<1e-6).ToArray();
            if(candidates.Length!=1)throw new InvalidDataException("Folded net does not match the cuboid vertices");
            vertexMap[name]=candidates[0];
        }
        var foldedFaces=faces.Select(f=>string.Concat(f.Names.Select(c=>vertexMap[c.ToString()]).Order())).ToArray();
        if(foldedFaces.Distinct().Count()!=6)throw new InvalidDataException("Box net folds multiple faces onto the same face");
        foreach(var pair in vertexMap)scene.ReviewNetVertices.Add(pair.Key,pair.Value);
        // Two visible correspondences establish panel roles without printing a
        // long table of all seam aliases inside the figure.
        string root=faces[0].Names;
        foreach(string edge in new[]{root[..2],root.Substring(1,2)})
        {
            string solidEdge=string.Concat(edge.Select(c=>vertexMap[c.ToString()]));
            scene.ReviewNetEdges.Add(new(edge,solidEdge));
            scene.Fact($"Equal(LengthOfLine({edge}),LengthOfLine({solidEdge}))","visible_edge_correspondence",$"net-map:{scene.ReviewNetEdges.Count-1}");
        }
    }
}
