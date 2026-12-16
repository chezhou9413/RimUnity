using RimUnity;
using PS=RimUnity.ParticleSystem;
using V=RimUnity.Vector3;
using S=RimUnity.ParticleSystemVertexStream;
namespace FullVerify;
sealed class Listener:MonoBehaviour
{
    readonly List<PS.Particle> particles=new();
    void OnParticleTrigger(){
        Runner.Count(this,"callback",1);
        foreach(var k in Enum.GetValues<ParticleSystemTriggerEventType>())
            Runner.Count(this,k.ToString(),GetComponent<PS>().GetTriggerParticles(k,particles));
    }
    void OnParticleCollision(GameObject other)=>Runner.Count(this,"collision",1);
}
static partial class Runner{
    static string[] Pages={"Facing","Atlas","Motion","Noise","Space","Physics","Trail","Strip","Line","Overflow"};
    static Gradient Ramp(bool inverse=false){
        var g=new Gradient();g.colorSpace=inverse?ColorSpace.Linear:ColorSpace.Gamma;
        g.SetKeys(new[]{new GradientColorKey(inverse?Color.red:new Color(0,1,1),0),new GradientColorKey(inverse?Color.yellow:new Color(1,0,1),1)},
        new[]{new GradientAlphaKey(1,0),new GradientAlphaKey(.35f,1)});return g;
    }
    static PS.MinMaxCurve Curve(float a=.5f,float b=1)=>new(1,AnimationCurve.Linear(0,a,1,b));
    static GameObject Child(GameObject parent,string name){
        var o=new GameObject(name);o.transform.SetParent(parent.transform,false);return o;
    }
    static PS Base(GameObject root,int i){
        var ps=root.AddComponent<PS>();ps.useAutoRandomSeed=false;ps.randomSeed=(uint)(23942+i);
        ps.main.startLifetime=1.45f;ps.main.startSpeed=new PS.MinMaxCurve(.55f,1.7f);ps.main.startSize=.48f;
        ps.main.startColor=new Color(.22f+.31f*(i%3),.78f,.95f-.2f*(i%4),.75f);
        ps.emission.rateOverTime=16;ps.emission.bursts=new[]{new PS.Burst(0,(short)8)};
        ps.shape.shapeType=ParticleSystemShapeType.Circle;ps.shape.rotation=new V(90,0,0);ps.shape.radius=.8f;
        var r=root.AddComponent<ParticleSystemRenderer>();r.sharedMaterial=i%2==0?alpha:add;
        r.vertexStreams=new[]{S.Position,S.Normal,S.Color,S.UV};r.sortMode=(ParticleSystemSortMode)(i%5);
        return ps;
    }
    static void Configure(string title){
        for(int i=0;i<12;i++){
            var o=new GameObject(title+(i+1));cells[o]=i+1;o.SetActive(false);o.layer=30;o.transform.position=Center(i);
            if(title=="Space"&&i<4){
                var cam=Child(o,"rt"+i).AddComponent<Camera>();
                cam.depth=i==0?4:i==1?float.NaN:-1;
                cam.cullingMask=0;
                cam.targetTexture=new RenderTexture(32,32,24,(int)UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm);
            }
            if(title=="Strip"||title=="Line")Strips(o,i,title=="Line");
            else{
                var ps=Base(o,i);var r=o.GetComponent<ParticleSystemRenderer>();
                switch(title){
                    case "Switch":Switch(ps,r,i);break;
                    case "Blend":Blend(ps,r,i);break;
                    case "Light":Light(ps,r,i);break;
                    case "Facing":Facing(ps,r,i);break;
                    case "Atlas":Atlas(ps,r,i);break;
                    case "Motion":Motion(ps,i);break;
                    case "Noise":ps.noise.enabled=true;ps.noise.quality=(ParticleSystemNoiseQuality)(i%3);
                        ps.noise.octaveCount=1+i/3%3;ps.noise.positionAmount=.4f;ps.noise.rotationAmount=.65f;ps.noise.sizeAmount=.2f;
                        ps.noise.strength=.6f;ps.noise.scrollSpeed=.27f;ps.noise.separateAxes=i>8;break;
                    case "Space":Space(ps,i);break;
                    case "Physics":Physics(ps,i);break;
                    case "Trail":Trails(ps,r,i);break;
                    case "Overflow":Overflow(ps,r,i);break;
                }
            }
            o.SetActive(true);
        }
    }
    static Mesh Shape(float z){
        var m=new Mesh();
        m.vertices=new[]{new V(-.55f,0,0),new V(.55f,0,0),new V(0,.5f,0),new V(0,0,z)};
        m.normals=new[]{V.up,V.up,V.up,z>0?V.up:V.forward};
        m.tangents=Enumerable.Repeat(new Vector4(1,0,0,1),4).ToArray();
        m.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};
        m.triangles=new[]{0,2,1,0,1,3,1,2,3,2,0,3};return m;
    }
    static void Facing(PS p,ParticleSystemRenderer r,int i){
        r.normalDirection=.6f;r.flip=new V(.4f,.2f,0);r.pivot=new V(.15f,-.1f,0);
        if(i<5)r.alignment=(ParticleSystemRenderSpace)i;
        if(i==2||i==6||i==11)p.transform.localScale=new V(i==2?1.2f:-1,.7f,1.3f);
        if(i==5||i==6){r.renderMode=ParticleSystemRenderMode.Stretch;r.velocityScale=.75f;r.lengthScale=1.7f;if(i==6)p.main.startSpeed=0;}
        if(i==7)r.renderMode=ParticleSystemRenderMode.HorizontalBillboard;
        if(i==8)r.renderMode=ParticleSystemRenderMode.VerticalBillboard;
        if(i>=9){
            r.renderMode=ParticleSystemRenderMode.Mesh;p.main.startSize=.95f;
            if(i==9)r.mesh=Shape(1);else r.SetMeshes(new[]{Shape(1),Shape(-.75f)});
            if(i==10){p.main.startSize3D=true;p.main.startSizeX=.65f;p.main.startSizeY=.85f;p.main.startSizeZ=1.2f;}
        }
        if(i>=9||i==3){p.main.startRotation3D=true;p.main.startRotationX=.38f;p.main.startRotationZ=.25f;
            p.rotationOverLifetime.enabled=true;p.rotationOverLifetime.separateAxes=true;p.rotationOverLifetime.y=.8f;}
    }
    static Texture2D Texture(int n){
        var tex=new Texture2D(16,16);var px=new Color32[256];
        for(int j=0;j<256;j++){
            int k=(j%16/8+j/128*2+n)%4;
            px[j]=new Color32((byte)(45+65*k),(byte)(245-60*k),(byte)(125+32*k),235);
        }
        tex.SetPixels32(px);tex.Apply();return tex;
    }
    static void Atlas(PS p,ParticleSystemRenderer r,int i){
        if(i<6){
            var a=p.textureSheetAnimation;a.enabled=true;a.timeMode=(ParticleSystemAnimationTimeMode)(i%3);a.fps=6;a.speedRange=new Vector2(.55f,1.7f);
            var tex=Texture(0);r.sharedMaterial=new Material(alpha);r.sharedMaterial.mainTexture=tex;
            if(i<3)a.numTilesX=a.numTilesY=2;
            else{
                a.mode=ParticleSystemAnimationMode.Sprites;
                for(int j=0;j<4;j++)a.AddSprite(Sprite.Create(j==0?tex:Texture(j),new Rect(0,0,8,8),new Vector2(.5f,.5f)));
            }
            r.vertexStreams=new[]{S.UV,S.UV2,S.AnimBlend};return;
        }
        p.colorOverLifetime.enabled=true;p.colorOverLifetime.color=i%2==0?new PS.MinMaxGradient(Ramp()):new PS.MinMaxGradient(Ramp(),Ramp(true));
        p.colorBySpeed.enabled=i>8;p.colorBySpeed.color=Ramp(true);p.colorBySpeed.range=new Vector2(.3f,2);
        p.customData.enabled=true;
        p.customData.SetMode(ParticleSystemCustomData.Custom1,ParticleSystemCustomDataMode.Vector);
        p.customData.SetMode(ParticleSystemCustomData.Custom2,ParticleSystemCustomDataMode.Vector);
        r.vertexStreams=i switch{
            6=>new[]{S.UV,S.Custom1XYZW,S.Custom2XYZW,S.VertexID},
            7=>new[]{S.UV,S.StableRandomXYZW,S.VaryingRandomXYZ,S.VertexID},
            8=>new[]{S.UV,S.SizeX,S.SizeXYZ,S.Rotation,S.Rotation3D},
            9=>new[]{S.UV,S.Center,S.Velocity,S.VertexID},
            10=>new[]{S.UV,S.UV2,S.AnimBlend,S.UV3,S.UV4,S.VertexID,S.VertexID},
            _=>new[]{S.Position,S.Normal,S.Color,S.UV,S.AgePercent,S.AnimFrame,S.Speed}
        };
    }
}
