using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CardboardXR.Demos;
using CardboardXR.Stereo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectBootstrap
{
    public static class SkunkJamSceneBuilder
    {
        const string Root="Assets/_Project/Demos/SkunkJam";
        const string Kit="Assets/SkunkJamXRKit";
        public const string ArenaScene=Root+"/Arena.unity";
        public const string RoomScene=Root+"/Room.unity";
        public const string CinemaScene=Root+"/Cinema.unity";
        public const string SettingsScene=Root+"/Settings.unity";
        static readonly Dictionary<string,Mesh> meshes=new();
        static readonly Dictionary<string,Material[]> groups=new();
        static readonly Dictionary<string,Material> mats=new();

        public static void EnsureScenes()
        {
            StereoBuilder.EnsureFolder(Root);
            StereoBuilder.EnsureFolder(Root+"/Generated");
            meshes.Clear();groups.Clear();mats.Clear();
            MakeScene(ArenaScene,SkunkJamStudioDemo.StudioMode.Arena);
            MakeScene(RoomScene,SkunkJamStudioDemo.StudioMode.Room);
            MakeScene(CinemaScene,SkunkJamStudioDemo.StudioMode.Cinema);
            MakeScene(SettingsScene,SkunkJamStudioDemo.StudioMode.Settings);
            AssetDatabase.SaveAssets();
        }
        static void MakeScene(string path,SkunkJamStudioDemo.StudioMode mode)
        {
            // Only these four generated scenes are rewritten. All upstream demo scenes remain intact.
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var demo=new GameObject("SkunkJam "+mode).AddComponent<SkunkJamStudioDemo>();demo.Mode=mode;
            var shader=Shader.Find("Universal Render Pipeline/Unlit");
            if(shader==null)throw new Exception("Missing URP Unlit shader");
            demo.LineMaterial=StereoBuilder.CreateMaterial("SJ Map Lines "+mode,shader,new Color(.59f,.8f,1),null,1,Root+"/Generated");
            demo.CinemaMaterial=StereoBuilder.CreateMaterial("SJ Cinema "+mode,shader,Color.white,null,1,Root+"/Generated");
            if(mode==SkunkJamStudioDemo.StudioMode.Arena)
            {
                var env=new GameObject("Original Arena Kit V2 / compact exhibit");
                env.AddComponent<VirtualEnvironment>();
                demo.EnvironmentRoot=env.transform;
                env.transform.position=new Vector3(0,-1.35f,1.5f);
                foreach(var file in new[]{"Assets/Resources/SJGame/RookSkin.bytes","Assets/Resources/SJGame/AR_Compact.json","Assets/Resources/SJGame/AR_Standard.json","Assets/Resources/SJGame/VertexSkin.shader","Assets/Resources/SJGame/SoftVapor.shader"})
                    if(!File.Exists(file))throw new Exception("Missing V011 gameplay asset: "+file);
                BuildArena(env.transform);
                // The original exhibit meshes are the collision geometry, including open doorways.
                foreach(var mf in env.GetComponentsInChildren<MeshFilter>())
                {
                    if(mf.name.Contains("Floor")||mf.name.Contains("Ceiling")||mf.name.Contains("Light"))continue;
                    var collider=mf.gameObject.AddComponent<MeshCollider>();collider.sharedMesh=mf.sharedMesh;
                }
                Physics.SyncTransforms();
                var opening=env.GetComponentsInChildren<MeshCollider>().FirstOrDefault(c=>c.name=="V2_Wall_OSB_Window");
                var door=env.GetComponentsInChildren<MeshCollider>().FirstOrDefault(c=>c.name=="V2_Wall_OSB_Doorway");
                if(opening==null||door==null||Blocks(opening,1.35f)||!Blocks(opening,.55f)||Blocks(door,.55f))
                    throw new Exception("Original window/door opening collider validation failed");
                Debug.Log("[SkunkJam] Arena window/door mesh collider gate passed.");
                RenderSettings.ambientMode=AmbientMode.Flat;
                RenderSettings.ambientLight=new Color(.65f,.65f,.65f);
            }
            EditorSceneManager.SaveScene(scene,path);
        }
        static bool Blocks(MeshCollider c,float y)
        {
            var t=c.transform;var a=t.TransformPoint(new Vector3(0,y,-.5f));var b=t.TransformPoint(new Vector3(0,y,.5f));
            return c.Raycast(new Ray(a,(b-a).normalized),out _,Vector3.Distance(a,b))||c.Raycast(new Ray(b,(a-b).normalized),out _,Vector3.Distance(a,b));
        }
        static void BuildArena(Transform parent)
        {
            // Original authored models: 7.2 m x 7.2 m warehouse gallery, no gameplay or weapons.
            for(int x=-3;x<=3;x++)for(int z=-2;z<=2;z++)
            {
                Put("V2_Warehouse_Floor_240",parent,x*2.4f,0,z*2.4f);
                Put("V2_Warehouse_Ceiling_240",parent,x*2.4f,3.6f,z*2.4f);
            }
            for(int i=-3;i<=3;i++){
                Put("V2_Warehouse_Wall_240",parent,i*2.4f,0,-6);
                Put("V2_Warehouse_Wall_240",parent,i*2.4f,0,6,180);
            }
            for(int i=-2;i<=2;i++){
                Put("V2_Warehouse_Wall_240",parent,-8.4f,0,i*2.4f,90);
                Put("V2_Warehouse_Wall_240",parent,8.4f,0,i*2.4f,-90);
            }
            Put("V2_Room_Open_Booth",parent,-1.9f,0,1.7f);
            Put("V2_Wall_OSB_Doorway",parent,1.7f,0,1.7f);
            Put("V2_Wall_OSB_Window",parent,2.65f,0,0.45f,90);
            Put("V2_Wall_OSB_240",parent,1.45f,0,2.9f);
            Put("V2_Wall_OSB_Low",parent,-1.8f,0,-0.15f);
            Put("V2_Plywood_Bench",parent,-1.9f,0,2.55f);
            Put("V2_Storage_Box_Large",parent,2.15f,0,2.4f);
            Put("V2_Drum_Blue",parent,2.8f,0,-2.4f);
            Put("V2_Folding_Table",parent,-2.6f,0,-2.35f);
            // Expand the original authored exhibit without replacing its central pieces.
            Put("V2_Room_Open_Booth",parent,-5.7f,0,2.6f);
            Put("V2_Wall_OSB_Doorway",parent,-4.8f,0,-.5f,90);
            Put("V2_Wall_OSB_Window",parent,-4.8f,0,-2.9f,90);
            Put("V2_Wall_OSB_240",parent,4.8f,0,2.4f,90);
            Put("V2_Wall_OSB_Doorway",parent,4.8f,0,0,90);
            Put("V2_Wall_OSB_Window",parent,4.8f,0,-2.4f,90);
            Put("V2_Plywood_Bench",parent,6.6f,0,3.6f);
            Put("V2_Storage_Box_Large",parent,-6.3f,0,-3.7f);
            for(int x=-2;x<=2;x+=2)for(int z=-2;z<=2;z+=2)Put("V2_Warehouse_Light",parent,x*2.4f,3.48f,z*2.4f);
        }
        static void Put(string name,Transform parent,float x,float y,float z,float yaw=0)
        {
            if(!meshes.ContainsKey(name))Import(name);
            var go=new GameObject(name);go.transform.SetParent(parent,false);
            go.transform.SetLocalPositionAndRotation(new Vector3(x,y,z),Quaternion.Euler(0,yaw,0));
            go.AddComponent<MeshFilter>().sharedMesh=meshes[name];
            var mr=go.AddComponent<MeshRenderer>();mr.sharedMaterials=groups[name];
            mr.shadowCastingMode=ShadowCastingMode.Off;mr.receiveShadows=false;
        }
        static float F(string s)=>float.Parse(s,CultureInfo.InvariantCulture);
        static Material Mat(string name)
        {
            if(mats.TryGetValue(name,out var mat))return mat;
            var tex=AssetDatabase.LoadAssetAtPath<Texture2D>(Kit+"/Textures/"+name+"_Base.png");
            if(tex==null)throw new Exception("Missing original arena texture "+name);
            mat=StereoBuilder.CreateMaterial("SJ "+name,Shader.Find("Universal Render Pipeline/Unlit"),Color.white,tex,1,Root+"/Generated");
            mats[name]=mat;return mat;
        }
        // Same explicit Unity-axis OBJ parsing as the original Arena Kit: preserves pivots,
        // UVs, supplied normals and material groups. No substitute primitive arena geometry.
        static void Import(string name)
        {
            var path=Kit+"/Models/"+name+".obj";
            if(!File.Exists(path))throw new Exception("Install the SkunkJam update assets first: "+path);
            var positions=new List<Vector3>();var uvs=new List<Vector2>();var normals=new List<Vector3>();
            var verts=new List<Vector3>();var uv=new List<Vector2>();var ns=new List<Vector3>();
            var idx=new Dictionary<(Vector3,Vector2,Vector3),int>();
            var materialNames=new List<string>();var triangles=new List<List<int>>();int group=-1;
            foreach(var line in File.ReadLines(path))
            {
                var s=line.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
                if(s.Length==0)continue;
                switch(s[0])
                {
                    case "v": positions.Add(new Vector3(F(s[1]),F(s[2]),F(s[3])));break;
                    case "vt": uvs.Add(new Vector2(F(s[1]),F(s[2])));break;
                    case "vn": normals.Add(new Vector3(F(s[1]),F(s[2]),F(s[3])));break;
                    case "usemtl":
                        group=materialNames.IndexOf(s[1]);
                        if(group<0){group=materialNames.Count;materialNames.Add(s[1]);triangles.Add(new List<int>());}break;
                    case "f":
                        if(group<0||s.Length!=4)throw new Exception("Non-triangulated OBJ: "+path);
                        for(int i=1;i<=3;i++)
                        {
                            var a=s[i].Split('/');
                            var key=(positions[int.Parse(a[0])-1],uvs[int.Parse(a[1])-1],normals[int.Parse(a[2])-1]);
                            if(!idx.TryGetValue(key,out var index))
                            {index=verts.Count;idx[key]=index;verts.Add(key.Item1);uv.Add(key.Item2);ns.Add(key.Item3);}
                            triangles[group].Add(index);
                        }break;
                }
            }
            var mesh=new Mesh{name=name};
            if(verts.Count>65535)mesh.indexFormat=IndexFormat.UInt32;
            mesh.SetVertices(verts);mesh.SetUVs(0,uv);mesh.SetNormals(ns);
            mesh.subMeshCount=triangles.Count;
            for(int i=0;i<triangles.Count;i++)mesh.SetTriangles(triangles[i],i,false);
            mesh.RecalculateBounds();
            meshes[name]=StereoBuilder.SaveAsset(mesh,Root+"/Generated/"+name+".asset");
            var mm=new Material[materialNames.Count];for(int i=0;i<mm.Length;i++)mm[i]=Mat(materialNames[i]);
            groups[name]=mm;
        }
    }
}
