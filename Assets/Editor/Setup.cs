using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using System.IO;
// Editor-only utility; this class is not part of runtime gameplay.
public static class Setup
{
    // Adds a command to the Unity Editor menu.
    [MenuItem("Alchemy 3D/Create Playable Scene")]
    public static void Create()
    {
        // Ensure the Resources and Scenes folders exist.
        Directory.CreateDirectory("Assets/Resources"); Directory.CreateDirectory("Assets/Scenes");
        // Create the material asset only if it does not already exist.
        if(!AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/WorldMaterial.mat")) AssetDatabase.CreateAsset(new Material(Shader.Find("Standard")),"Assets/Resources/WorldMaterial.mat");
        // Create a new empty scene in the editor.
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        // Build the actual scene in edit mode and serialize gameplay references.
        var level=new GameObject("Alchemy Level").AddComponent<AlchemistLevel>();
        // Create flat Unity Terrain for the assignment; hide its heightmap to avoid overlapping the visible floor.
        // Reuse the same TerrainData asset instead of generating a new copy each time.
        const string terrainPath = "Assets/Scenes/LabTerrain.asset";
        var data = AssetDatabase.LoadAssetAtPath<TerrainData>(terrainPath);
        if (data == null)
        {
            data = new TerrainData();
            AssetDatabase.CreateAsset(data, terrainPath);
        }
        data.heightmapResolution = 33;
        data.size = new Vector3(24, 1, 24);
        data.SetHeights(0,0,new float[33,33]); EditorUtility.SetDirty(data); var terrainObject=Terrain.CreateTerrainGameObject(data); terrainObject.name="Lab Terrain"; terrainObject.transform.position=Vector3.down*.25f; terrainObject.GetComponent<Terrain>().drawHeightmap=false;
        // Build the visible floor and enclosing walls using solid primitives.
        Shape("Lab floor",PrimitiveType.Cube,new Vector3(12,-.05f,12),new Vector3(24,.1f,24),new Color(.28f,.31f,.34f));
        Color wall=new Color(.23f,.29f,.36f);
        Shape("North wall",PrimitiveType.Cube,new Vector3(12,2.5f,24),new Vector3(24,5,.3f),wall);
        Shape("South wall",PrimitiveType.Cube,new Vector3(12,2.5f,0),new Vector3(24,5,.3f),wall);
        Shape("West wall",PrimitiveType.Cube,new Vector3(0,2.5f,12),new Vector3(.3f,5,24),wall);
        Shape("East wall",PrimitiveType.Cube,new Vector3(24,2.5f,12),new Vector3(.3f,5,24),wall);
        Shape("Ceiling",PrimitiveType.Cube,new Vector3(12,5,12),new Vector3(24,.2f,24),wall);
        // Create six fixed shelf positions and place one shuffled ingredient at each position.
        for(int i=0;i<6;i++){
            var c=new Vector2Int(i+3,10); var p=Pos(c);
            Shape("Ingredient shelf",PrimitiveType.Cube,p+Vector3.up*.6f,new Vector3(1.8f,1.2f,1.5f),new Color(.35f,.19f,.09f));
            // Use the shuffled ID to select the correct ingredient name and color.
            int id=i; var o=Shape(names[id],PrimitiveType.Sphere,p+Vector3.up*1.55f,Vector3.one*.65f,colors[id]);
            level.ingredientObjects[id]=o;
        }
        // Create fixed preparation stations; only the ingredient locations are shuffled.
        level.stationObjects[0]=Station(false,"Water / base liquid",new Vector2Int(2,3),Color.cyan);
        level.stationObjects[1]=Station(true,"Cutting station",new Vector2Int(2,6),new Color(.75f,.55f,.3f));
        level.stationObjects[2]=Station(false,"Heating station",new Vector2Int(9,6),new Color(1,.25f,.05f));
        level.stationObjects[3]=Station(false,"Cauldron / mixing",new Vector2Int(9,3),new Color(.25f,.12f,.45f));
        level.stationObjects[4]=Station(false,"Serving station",new Vector2Int(6,2),Color.green);
        // Central workbench blocks grid cells for the reachability check.
        Shape("Central workbench",PrimitiveType.Cube,new Vector3(12,.6f,12),new Vector3(3.8f,1.2f,3.8f),new Color(.35f,.23f,.16f));
        // Create the first-person player at a free grid cell.
        var player=new GameObject("First person player").transform; player.position=Pos(new Vector2Int(5,3));
        // CharacterController handles collision-aware movement without a dynamic Rigidbody.
        var controller=player.gameObject.AddComponent<CharacterController>(); controller.height=1.8f;controller.center=Vector3.up*.9f;controller.radius=.32f;
        // Parent the camera to the player at eye height so it follows movement.
        var eye=new GameObject("First person camera").transform;eye.SetParent(player,false);eye.localPosition=Vector3.up*1.65f;
        // Configure camera clipping and attach the audio listener.
        var cam=eye.gameObject.AddComponent<Camera>();cam.tag="MainCamera";cam.nearClipPlane=.1f;cam.farClipPlane=60f;eye.gameObject.AddComponent<AudioListener>();
        // Disable real-time shadows and provide ambient illumination.
        RenderSettings.ambientLight=new Color(.55f,.55f,.55f);
        // Distribute point lights across the ceiling for even indoor lighting.
        for(int x=4;x<=20;x+=8) for(int z=4;z<=20;z+=8){var o=new GameObject("Ceiling lamp");o.transform.position=new Vector3(x,4.5f,z);var l=o.AddComponent<Light>();l.type=LightType.Point;l.range=13;l.intensity=1.6f;l.shadows=LightShadows.None;l.renderMode=LightRenderMode.ForcePixel;}
        level.playerController=controller; level.playerCamera=cam;
        EditorUtility.SetDirty(level);
        // Save the scene as a Unity asset.
        EditorSceneManager.SaveScene(scene,"Assets/Scenes/Alchemy3D.unity");
        // Register the scene as the first enabled build scene.
        EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene("Assets/Scenes/Alchemy3D.unity",true)};
        // Persist asset changes to disk.
        AssetDatabase.SaveAssets();
    }

    static readonly string[] names = {"Ember Root", "Nightbell Leaves", "Sun Honey", "Moonstone", "Frost Lily", "Dragon Scale"};
    static readonly Color[] colors = {new Color(1,.25f,.08f), new Color(.45f,.2f,.8f), Color.yellow, Color.cyan, new Color(.65f,.9f,1), Color.green};
    static Vector3 Pos(Vector2Int c)=>new Vector3(c.x*2+1,0,c.y*2+1);
    // Save colored materials as assets so they survive scene reloads and builds.
    static Material GetMaterial(Color color)
    {
        string path="Assets/Resources/Lab_"+ColorUtility.ToHtmlStringRGBA(color)+".mat";
        var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
        if(!mat){mat=new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/WorldMaterial.mat"));mat.color=color;AssetDatabase.CreateAsset(mat,path);}
        return mat;
    }
    // Creates a primitive with a material and optional physical collider.
    static GameObject Shape(string name, PrimitiveType type, Vector3 p, Vector3 scale, Color color, bool solid=true)
    {
        var o=GameObject.CreatePrimitive(type); o.name=name; o.transform.position=p; o.transform.localScale=scale;
        // Disable shadows to reduce visual flickering; use a separate material for each object color.
        var r=o.GetComponent<Renderer>(); r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows=false; r.sharedMaterial=GetMaterial(color);
        if(!solid) o.GetComponent<Collider>().enabled=false;
        return o;
    }
    // Build a station table and interactable top; mark its grid cell as occupied.
    static GameObject Station(bool cutting,string name,Vector2Int c,Color color)
    {
        var p=Pos(c);
        Shape(name+" table",PrimitiveType.Cube,p+Vector3.up*.55f,new Vector3(1.8f,1.1f,1.8f),new Color(.35f,.24f,.16f));
        var o=Shape(name,cutting?PrimitiveType.Cube:PrimitiveType.Cylinder,p+Vector3.up*1.4f,new Vector3(1.1f,.3f,1.1f),color);
        return o;
    }
}
