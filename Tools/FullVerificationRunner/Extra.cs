using RimUnity;
using PS=RimUnity.ParticleSystem;
using S=RimUnity.ParticleSystemVertexStream;
namespace FullVerify;
static partial class Runner
{
    static void Switch(PS p,ParticleSystemRenderer r,int i)
    {
        if(i<2){
            r.renderMode=ParticleSystemRenderMode.Mesh;r.mesh=Shape(1);
            if(i==0){r.vertexStreams=new[]{S.UV,S.VertexID};move.Add(t=>r.enabled=t<40||t>90);}
        }else if(i==2){Trails(p,r,2);}
        else if(i<=8)Atlas(p,r,i+3);
        else Atlas(p,r,i-9);
    }
    static void Blend(PS p,ParticleSystemRenderer r,int i)
    {
        int mode=i<6?2:i-6;
        if(i==11)mode=6;
        var m=MaterialFor("RimUnity_StandardParticle"+mode);
        m.SetFloat("_Mode",mode);
        m.SetFloat("_ColorMode",i%6);
        m.SetVector("_ColorAddSubDiff",new Vector4(i%6>=4?-1:1,i%6==5?1:0,0,0));
        m.SetFloat("_FlipbookMode",1);
        m.color=new Color(.85f,.52f,.37f,.92f);
        Atlas(p,r,i%3);
        m.mainTexture=Texture(1);
        r.sharedMaterial=m;
        p.main.startSize=.86f;
    }
    static void Light(PS p,ParticleSystemRenderer r,int i)
    {
        if(i<6)Facing(p,r,i==5?11:i);
        else if(i<9)Trails(p,r,i);
        else Facing(p,r,i);
        var mat=MaterialFor("FullVerify_Light");
        r.sharedMaterial=mat;
        if(p.trails.enabled)r.trailMaterial=mat;
    }
}
