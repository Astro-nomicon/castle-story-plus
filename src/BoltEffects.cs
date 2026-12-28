using UnityEngine;
using SoundEngine = Brix.Audio.SoundEngine;

internal enum BoltHit : byte { Pierce, Unit, Surface }

public sealed class BoltEffects : MonoBehaviour
{
    static readonly AudioClip[] sounds=new AudioClip[4];
    static Material burstMaterial;
    Mesh burst;
    Vector3[] vertices;
    Vector3[] speeds;
    float age;
    internal static void Sound(Vector3 p,bool hit,BoltKind kind)
    {
        var camera=StoryProbe.MainCamera();
        if(!camera || BoltSound.Level(p,camera,hit)<=0f)return;
        int k=(hit?2:0)+(kind==BoltKind.Iron?1:0);
        if(!sounds[k]){
            const int rate=22050;
            var samples=new float[rate/2];
            var random=new System.Random(k+41);
            float low=0;
            for(int i=0;i<samples.Length;i++){
                float t=(float)i/rate;
                float noise=(float)random.NextDouble()*2-1;
                low+=.35f*(noise-low);
                float body=Mathf.Sin(t*(hit?930:1350)-250*t)*.35f*Mathf.Exp(-t*(hit?28:12));
                float edge=Mathf.Sin(t*11615)*.15f*Mathf.Exp(-t*15);
                samples[i]=Mathf.Clamp(body+low*1.6f*Mathf.Exp(-t*(hit?38:65))+(k==3?edge:0),-1,1);
            }
            sounds[k]=AudioClip.Create(hit?"Bolt strike":"Bow release",samples.Length,1,rate,false);
            sounds[k].SetData(samples,0);
        }
        var emitter=new GameObject("Ballista SFX");
        emitter.transform.position=p;
        var source=emitter.AddComponent<AudioSource>();
        source.clip=sounds[k];
        source.spatialBlend=0f;
        source.panStereo=0f;
        source.dopplerLevel=0f;
        emitter.AddComponent<BoltSound>().Play(source,hit);
    }
    internal static void Impact(Vector3 p,BoltKind kind,BoltHit hit,Quaternion pose,GameObject unit,BallistaRack rack)
    {
        if(!StoryProbe.MainCamera())return;
        Sound(p,true,kind);
        var axis=(pose*BallistaFire.Stroke).normalized;
        if(hit==BoltHit.Surface || (hit==BoltHit.Unit && kind==BoltKind.Wood && unit)){
            var stuck=new GameObject("Embedded "+kind+" bolt");
            stuck.layer=rack.slots[6].gameObject.layer;
            stuck.AddComponent<MeshFilter>().sharedMesh=rack.variants[12+(int)kind-1];
            stuck.AddComponent<MeshRenderer>().sharedMaterial=rack.slots[6].GetComponent<MeshRenderer>().sharedMaterial;
            stuck.transform.rotation=pose;
            stuck.transform.position=p+axis*(unit ? .62f : .46f)-pose*BallistaFire.Tip;
            if(unit)stuck.transform.SetParent(unit.transform,true);
            stuck.AddComponent<EmbeddedBolt>().life=unit?5f:8f;
        }
        if(!burstMaterial){
            var shader=Shader.Find("Sprites/Default");
            if(!shader)return;
            burstMaterial=new Material(shader);
        }
        var effect=new GameObject("Bolt impact");
        effect.transform.position=p+Vector3.up*.12f;
        effect.AddComponent<MeshRenderer>().sharedMaterial=burstMaterial;
        effect.AddComponent<BoltEffects>().Burst(kind,axis);
    }

    // One dynamic mesh for the entire burst. No physics bodies or extra hits.
    void Burst(BoltKind kind,Vector3 incoming){
        const int count=16;
        vertices=new Vector3[count*6];
        speeds=new Vector3[count];
        var colors=new Color[vertices.Length];
        var faces=new int[count*24];
        for(int i=0;i<count;i++){
            float a=i*2.4f;
            var outward=new Vector3(Mathf.Cos(a),.45f+(i%5)*.24f,Mathf.Sin(a));
            speeds[i]=outward*(2.1f+i%4*.72f)-incoming*.85f;
            var color=i%3==0?new Color(1f,1f,.88f):
                kind==BoltKind.Iron ? new Color(1f,.67f,.12f) : new Color(.93f,.51f,.15f);
            int b=i*6;
            for(int j=0;j<6;j++)colors[b+j]=color;
            for(int j=0;j<4;j++){
                int f=i*24+j*6;
                faces[f]=b;faces[f+1]=b+2+j;faces[f+2]=b+2+(j+1)%4;
                faces[f+3]=b+1;faces[f+4]=faces[f+2];faces[f+5]=faces[f+1];
            }
        }
        burst=new Mesh();
        burst.MarkDynamic();
        gameObject.AddComponent<MeshFilter>().sharedMesh=burst;
        Shape();
        burst.colors=colors;
        burst.triangles=faces;
        Destroy(gameObject,.58f);
    }
    void Shape(){
        float scale=Mathf.Clamp01(1-age/.58f);
        for(int i=0;i<speeds.Length;i++){
            var speed=speeds[i];
            var center=speed*age+Physics.gravity*(.5f*age*age);
            var rot=Quaternion.LookRotation(speed+Physics.gravity*age);
            var length=rot*Vector3.forward*((i%3==0 ? .54f : .33f)*scale);
            var width=rot*Vector3.right*(.105f*scale);
            var height=rot*Vector3.up*(.105f*scale);
            int b=6*i;
            vertices[b]=center+length;vertices[b+1]=center-length;
            vertices[b+2]=center+width;vertices[b+3]=center+height;
            vertices[b+4]=center-width;vertices[b+5]=center-height;
        }
        burst.vertices=vertices;
        burst.RecalculateBounds();
    }
    void Update(){age+=Time.deltaTime;Shape();}
    void OnDestroy(){if(burst)Destroy(burst);}
}

public sealed class EmbeddedBolt : MonoBehaviour
{
    internal float life;
    Vector3 originalScale;
    void Start(){originalScale=transform.localScale;}
    void Update(){
        life-=Time.deltaTime;
        if(life<=0)Destroy(gameObject);
        else if(life<.35f){
            var tip=transform.TransformPoint(BallistaFire.Tip);
            transform.localScale=originalScale*(life/.35f);
            transform.position+=tip-transform.TransformPoint(BallistaFire.Tip);
        }
    }
    void OnDisable(){Destroy(gameObject);}
}

// Mono, centered in both channels. A strategy camera can be far from the
// Unity listener, so attenuate by camera distance without listener panning.
public sealed class BoltSound : MonoBehaviour
{
    AudioSource source;
    bool impact;

    internal static float Level(Vector3 position,Camera camera,bool impact)
    {
        if(!camera || SoundEngine.mute || !SoundEngine.GameIsReady || !SoundEngine.WindowsFocused)return 0f;
        // SoundEngine.ApplySFXVolume uses the 0..99 RTPC scale.
        float gain=Mathf.Clamp(SoundEngine.volumeMaster*SoundEngine.volumeSFX/100f,0f,99f)/100f;
        float distance=Vector3.Distance(camera.transform.position,position);
        float attenuation=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(12f,80f,distance));
        return (impact ? .33f : .42f)*gain*attenuation;
    }
    internal void Play(AudioSource audioSource,bool hit)
    {
        source=audioSource;
        impact=hit;
        source.volume=Level(transform.position,StoryProbe.MainCamera(),impact);
        source.Play();
    }
    void Update()
    {
        if(!source || !source.isPlaying){Destroy(gameObject);return;}
        source.volume=Level(transform.position,StoryProbe.MainCamera(),impact);
    }
}
