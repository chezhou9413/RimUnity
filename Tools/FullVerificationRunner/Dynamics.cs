using RimUnity;
using PS=RimUnity.ParticleSystem;
using V=RimUnity.Vector3;
namespace FullVerify;
static partial class Runner{
    static void Motion(PS p,int i){
        p.shape.shapeType=i%3==0?ParticleSystemShapeType.Circle:i%3==1?ParticleSystemShapeType.SingleSidedEdge:ParticleSystemShapeType.CircleEdge;
        p.shape.arc=270;p.shape.arcMode=p.shape.radiusMode=i%2==0?ParticleSystemShapeMultiModeValue.Loop:ParticleSystemShapeMultiModeValue.PingPong;
        p.shape.arcSpeed=p.shape.radiusSpeed=Curve(.35f,1.1f);
        var v=p.velocityOverLifetime;v.enabled=true;v.orbitalY=.85f;v.x=Curve(.4f,-.4f);v.radial=.4f;v.speedModifier=Curve(.8f,1);
        p.limitVelocityOverLifetime.enabled=true;p.limitVelocityOverLifetime.dampen=.2f;p.limitVelocityOverLifetime.separateAxes=i%2==0;
        p.limitVelocityOverLifetime.limitX=p.limitVelocityOverLifetime.limitY=p.limitVelocityOverLifetime.limitZ=Curve(1.6f,.65f);
        p.forceOverLifetime.enabled=true;p.forceOverLifetime.z=.45f;
        var s=p.sizeOverLifetime;var b=p.sizeBySpeed;var rot=p.rotationOverLifetime;var speed=p.rotationBySpeed;
        s.enabled=b.enabled=rot.enabled=speed.enabled=true;
        s.separateAxes=b.separateAxes=rot.separateAxes=speed.separateAxes=i%2==1;
        s.size=s.x=s.z=Curve(1.3f,.5f);b.x=b.y=b.size=Curve(.8f,1.1f);
        rot.x=rot.z=.9f;speed.z=speed.y=Curve();
        if(i>=6){
            p.externalForces.enabled=true;
            if(i==6){var wind=p.gameObject.AddComponent<WindZone>();wind.windPulseMagnitude=wind.windTurbulence=0;wind.windMain=.4f;}
            if(i>6){var f=p.gameObject.AddComponent<ParticleSystemForceField>();f.endRange=3;f.directionX=.6f;p.externalForces.AddInfluence(f);}
        }
    }
    static void Space(PS p,int i){
        var pos=Center(i);
        var anchor=Child(p.gameObject,"frame").transform;
        p.main.simulationSpace=(ParticleSystemSimulationSpace)(i/3%3);
        p.main.scalingMode=(ParticleSystemScalingMode)(i%3);
        p.main.customSimulationSpace=anchor;
        p.transform.localScale=new V(.8f,1.12f,.9f);
        p.inheritVelocity.enabled=true;p.inheritVelocity.mode=(ParticleSystemInheritVelocityMode)(i%2);p.inheritVelocity.curve=.27f;
        move.Add(t=>{
            p.transform.position=pos+new V(MathF.Sin(t*.045f),0,0);
            anchor.localPosition=new V(0,0,.4f*MathF.Cos(t*.05f));
            anchor.localRotation=Quaternion.Euler(0,t*.9f,0);anchor.localScale=new V(.9f+.1f*MathF.Sin(t*.05f),1.05f,.85f);
        });
    }
    static void Physics(PS p,int i){
        p.gameObject.AddComponent<Listener>();p.shape.enabled=false;p.main.startSpeed=3;p.main.startSize=.25f;
        var c=Child(p.gameObject,"target").AddComponent<SphereCollider>();c.radius=.55f;c.center=new V(0,0,1.25f);
        p.main.startLifetime=.95f;
        if(i%4<2){
            p.trigger.enabled=true;p.trigger.SetCollider(0,c);p.trigger.colliderQueryMode=(ParticleSystemColliderQueryMode)(i/4);
            p.trigger.enter=p.trigger.exit=p.trigger.inside=p.trigger.outside=ParticleSystemOverlapAction.Callback;
            if(i%4==1)p.trigger.enter=ParticleSystemOverlapAction.Kill;
        }else if(i%4==2){p.collision.enabled=true;p.collision.type=ParticleSystemCollisionType.World;p.collision.sendCollisionMessages=true;}
        if(i<4)return;
        var q=Base(Child(p.gameObject,"child"),i+4);q.main.playOnAwake=false;q.main.loop=false;q.main.duration=.12f;
        q.main.startLifetime=.45f;q.main.startSize=.2f;q.emission.rateOverTime=0;q.emission.bursts=new[]{new PS.Burst(0,(short)2)};
        q.inheritVelocity.enabled=true;q.inheritVelocity.curve=.2f;
        p.subEmitters.enabled=true;
        var kind=i%4==0?ParticleSystemSubEmitterType.Trigger:i%4==2?ParticleSystemSubEmitterType.Collision:
            i%4==1?ParticleSystemSubEmitterType.Birth:ParticleSystemSubEmitterType.Death;
        p.subEmitters.AddSubEmitter(q,kind,ParticleSystemSubEmitterProperties.InheritColor|ParticleSystemSubEmitterProperties.InheritSize|ParticleSystemSubEmitterProperties.InheritRotation);
    }
    static void Trails(PS p,ParticleSystemRenderer r,int i){
        var t=p.trails;t.enabled=true;t.textureMode=(ParticleSystemTrailTextureMode)(i%5);t.minVertexDistance=.012f;t.lifetime=1.2f;
        t.sizeAffectsLifetime=i%2==0;t.sizeAffectsWidth=i%3!=0;t.inheritParticleColor=i%2==0;t.worldSpace=i>=5;t.dieWithParticles=i<5;
        if(i%2==1){t.widthOverTrail=Curve(.3f,.04f);t.colorOverLifetime=Ramp();t.colorOverTrail=Ramp(true);}else t.widthOverTrail=.21f;
        if(i>=10){t.mode=ParticleSystemTrailMode.Ribbon;t.ribbonCount=i-9;}
        p.main.startLifetime=.9f;r.trailMaterial=r.sharedMaterial;
        if(i>=5&&i<=7)r.vertexStreams=new[]{ParticleSystemVertexStream.UV,ParticleSystemVertexStream.AgePercent};
    }
    static void Overflow(PS p,ParticleSystemRenderer r,int i){
        if(i==3){
            r.renderMode=ParticleSystemRenderMode.Mesh;r.mesh=Shape(1);
            r.vertexStreams=new[]{ParticleSystemVertexStream.UV,ParticleSystemVertexStream.VertexID};
            move.Add(t=>r.enabled=t<40||t>90);
        }
        if(i==1)Trails(p,r,2);
        if(i>=2&&i<6||i==0){
            int n=i==5?16500:6000;
            p.main.maxParticles=18000;p.main.startSize=.032f;p.main.startSpeed=.1f;p.main.startLifetime=4;
            p.emission.rateOverTime=0;p.emission.bursts=new[]{new PS.Burst(0,(short)n)};
        }
        if(i==6||i==7){
            Trails(p,r,0);p.trails.minVertexDistance=.0001f;p.trails.sizeAffectsLifetime=false;p.trails.lifetime=3;
            p.main.startLifetime=3;p.main.startSize=.08f;p.emission.rateOverTime=0;p.emission.bursts=new[]{new PS.Burst(0,(short)84)};
            p.main.startSpeed=.85f;
        }
        if(i==8)r.vertexStreams=new[]{ParticleSystemVertexStream.Position,ParticleSystemVertexStream.Color};
        if(i==9)r.vertexStreams=Array.Empty<ParticleSystemVertexStream>();
    }
    static void Strips(GameObject o,int i,bool line){
        var pos=Center(i);
        var m=i%2==0?alpha:add;
        var mode=(LineTextureMode)(i%5);var alignment=(LineAlignment)(i%2);
        int corner=i%3==0?3:0,cap=i%4==0?4:0;
        var curve=AnimationCurve.Linear(0,.1f,1,.44f);
        if(line){
            o.transform.localScale=new V(1.14f,.9f,.85f);o.transform.rotation=Quaternion.Euler(0,12,0);
            var l=Child(o,"line").AddComponent<LineRenderer>();l.sharedMaterial=m;l.generateLightingData=i%2==0;
            l.textureMode=mode;l.alignment=alignment;l.numCornerVertices=corner;l.numCapVertices=cap;
            l.useWorldSpace=i<5;l.loop=i%3==1;l.widthCurve=curve;l.colorGradient=Ramp();
            l.positionCount=i==10?2:i==11?128:12;
            for(int j=0;j<l.positionCount;j++){
                float f=(float)j/(l.positionCount-1);
                var v=l.loop?new V(3*MathF.Cos(f*5.9f),0,2*MathF.Sin(f*5.9f)):new V(f*6-3,0,1.2f*MathF.Sin(f*8));
                l.SetPosition(j,l.useWorldSpace?pos+v:v);
            }
            // A/B are frozen releases. Current builds must draw the original inputs in the normal frame.
            if(Verse.GenCommandLine.CommandLineArgPassed("nativeLines")){
                if(i==4)l.numCornerVertices=3;
            }
            else if(l.loop||mode==LineTextureMode.RepeatPerSegment||mode==LineTextureMode.DistributePerSegment||mode==LineTextureMode.Static){
                l.enabled=true;o.SetActive(true);
                void Unsupported(){
                    try{HarmonyLib.AccessTools.Method(typeof(LineRenderer),"Draw").Invoke(l,new object[]{Camera.main});}
                    catch(System.Reflection.TargetInvocationException ex)when(ex.InnerException is NotSupportedException){
                        Count(l,ex.InnerException.Message,1);return;
                    }
                    throw new InvalidOperationException("Unexpected line support");
                }
                if(mode==LineTextureMode.RepeatPerSegment){Unsupported();l.positions=new[]{l.positions[0],l.positions[^1]};}
                if(l.loop){Unsupported();l.loop=false;l.positions=l.positions.Append(l.positions[0]).ToArray();}
                if(mode==LineTextureMode.DistributePerSegment||mode==LineTextureMode.Static){Unsupported();l.textureMode=LineTextureMode.Stretch;}
            }
        }else{
            var t=o.AddComponent<TrailRenderer>();t.sharedMaterial=m;t.generateLightingData=i%2==0;
            t.textureMode=mode;t.alignment=alignment;t.numCornerVertices=corner;t.numCapVertices=cap;
            t.minVertexDistance=.03f;t.time=.86f;t.widthCurve=curve;t.colorGradient=Ramp();t.autodestruct=i==11;
            move.Add(f=>{
                if(!o)return;
                t.emitting=f<37||f>98&&i!=11;
                if(f==2)for(int j=0;j<24;j++)t.AddPosition(pos+new V(j*.08f-2,0,1));
                o.transform.position=pos+new V(3*MathF.Sin(f*.055f),0,1.65f*MathF.Sin(f*.11f));
            });
        }
    }
}
