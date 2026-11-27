using System.Collections.Generic;
using UnityEngine;

namespace SaltLine
{
    /// <summary>
    /// Render-only beveled box. Its dimensions exactly match the original gameplay AABB.
    /// World-metre UVs keep long walls from stretching one copy of their source PBR map.
    /// This mesh is not used for authoritative movement or bullet collision.
    /// </summary>
    public static class QualityBlockMesh
    {
        public static Mesh Build(Vector3 dimensions, float requestedBevel, float metresPerTile = 2.25f)
        {
            Vector3 h = dimensions * 0.5f;
            float b = Mathf.Clamp(requestedBevel, 0f,
                Mathf.Min(dimensions.x, Mathf.Min(dimensions.y, dimensions.z)) * 0.12f);
            // Avoid zero-thickness bevel faces on very thin ground slabs.
            b = Mathf.Max(0.001f, b);
            float x=h.x, y=h.y, z=h.z;
            float a=x-b, c=y-b, d=z-b;
            var verts=new List<Vector3>(160);
            var normals=new List<Vector3>(160);
            var uvs=new List<Vector2>(160);
            var indices=new List<int>(256);
            void Face(Vector3 outward, params Vector3[] polygon)
            {
                int start=verts.Count;
                var n=outward.normalized;
                foreach(var p in polygon)
                {
                    verts.Add(p);normals.Add(n);
                    Vector2 uv;
                    if(Mathf.Abs(n.y)>=Mathf.Abs(n.x) && Mathf.Abs(n.y)>=Mathf.Abs(n.z))
                        uv=new Vector2(p.x,p.z);
                    else if(Mathf.Abs(n.x)>Mathf.Abs(n.z)) uv=new Vector2(p.z,p.y);
                    else uv=new Vector2(p.x,p.y);
                    uvs.Add(uv/Mathf.Max(.1f,metresPerTile));
                }
                bool forward=Vector3.Dot(Vector3.Cross(polygon[1]-polygon[0],polygon[2]-polygon[0]),n)>0;
                for(int i=1;i<polygon.Length-1;i++)
                {
                    indices.Add(start);
                    indices.Add(start+(forward?i:i+1));
                    indices.Add(start+(forward?i+1:i));
                }
            }
            Face(Vector3.right, new Vector3(x,-c,-d),new Vector3(x,c,-d),new Vector3(x,c,d),new Vector3(x,-c,d));
            Face(Vector3.left, new Vector3(-x,-c,-d),new Vector3(-x,-c,d),new Vector3(-x,c,d),new Vector3(-x,c,-d));
            Face(Vector3.up, new Vector3(-a,y,-d),new Vector3(-a,y,d),new Vector3(a,y,d),new Vector3(a,y,-d));
            Face(Vector3.down, new Vector3(-a,-y,-d),new Vector3(a,-y,-d),new Vector3(a,-y,d),new Vector3(-a,-y,d));
            Face(Vector3.forward, new Vector3(-a,-c,z),new Vector3(a,-c,z),new Vector3(a,c,z),new Vector3(-a,c,z));
            Face(Vector3.back, new Vector3(-a,-c,-z),new Vector3(-a,c,-z),new Vector3(a,c,-z),new Vector3(a,-c,-z));
            foreach(float sx in new[]{-1f,1f})foreach(float sy in new[]{-1f,1f})
                Face(new Vector3(sx,sy,0),new Vector3(sx*x,sy*c,-d),new Vector3(sx*x,sy*c,d),
                    new Vector3(sx*a,sy*y,d),new Vector3(sx*a,sy*y,-d));
            foreach(float sx in new[]{-1f,1f})foreach(float sz in new[]{-1f,1f})
                Face(new Vector3(sx,0,sz),new Vector3(sx*x,-c,sz*d),new Vector3(sx*x,c,sz*d),
                    new Vector3(sx*a,c,sz*z),new Vector3(sx*a,-c,sz*z));
            foreach(float sy in new[]{-1f,1f})foreach(float sz in new[]{-1f,1f})
                Face(new Vector3(0,sy,sz),new Vector3(-a,sy*y,sz*d),new Vector3(a,sy*y,sz*d),
                    new Vector3(a,sy*c,sz*z),new Vector3(-a,sy*c,sz*z));
            foreach(float sx in new[]{-1f,1f})foreach(float sy in new[]{-1f,1f})foreach(float sz in new[]{-1f,1f})
                Face(new Vector3(sx,sy,sz),new Vector3(sx*x,sy*c,sz*d),
                    new Vector3(sx*a,sy*y,sz*d),new Vector3(sx*a,sy*c,sz*z));
            var mesh=new Mesh(); mesh.name="SaltLine_Bevel_Tile";
            mesh.SetVertices(verts);mesh.SetNormals(normals);mesh.SetUVs(0,uvs);mesh.SetTriangles(indices,0);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
