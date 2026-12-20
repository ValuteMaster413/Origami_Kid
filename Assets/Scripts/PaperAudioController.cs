using System;
using UnityEngine;
using UnityEngine.InputSystem;

// Presentation-only audio: no changes to fold geometry, scoring or input.
[DisallowMultipleComponent]
public sealed class PaperAudioController : MonoBehaviour
{
    [Serializable]
    public sealed class ClipBank
    {
        public AudioClip[] clips = Array.Empty<AudioClip>();
        [Range(0,1)] public float volume = .7f;
        [NonSerialized] private int lastIndex = -1;
        public ClipBank(float volume) { this.volume=volume; }

        internal AudioClip Pick(System.Random random)
        {
            if(clips==null||clips.Length==0)return null;
            int first=random.Next(clips.Length), chosen=-1;
            for(int i=0;i<clips.Length;i++)
            {
                int index=(first+i)%clips.Length;
                if(!clips[index])continue;
                if(chosen<0)chosen=index;
                if(index!=lastIndex){chosen=index;break;}
            }
            if(chosen<0)return null;
            lastIndex=chosen;return clips[chosen];
        }
    }

    [Header("Volumes")]
    [SerializeField,Range(0,1)] private float masterVolume=.85f;
    [SerializeField,Range(0,1)] private float paperVolume=.85f;
    [SerializeField,Range(0,1)] private float uiVolume=.55f;
    [SerializeField,Range(0,1)] private float musicVolume=.30f;
    [SerializeField,Range(0,1)] private float ambientVolume=.25f;
    [SerializeField,Range(0,.15f)] private float pitchVariation=.045f;

    [Header("Paper — short one shots")]
    [SerializeField] private ClipBank grab=new ClipBank(.48f);
    [SerializeField] private ClipBank foldCommit=new ClipBank(.84f);
    [SerializeField] private ClipBank unfoldCommit=new ClipBank(.66f);
    [SerializeField] private ClipBank snap=new ClipBank(.45f);
    [SerializeField] private ClipBank undo=new ClipBank(.66f);
    [SerializeField] private ClipBank newSheet=new ClipBank(.75f);
    [SerializeField] private ClipBank blocked=new ClipBank(.34f);

    [Header("Paper — rustle during actual motion (short samples)")]
    [SerializeField] private ClipBank foldingMotion=new ClipBank(.65f);
    [SerializeField] private ClipBank openingMotion=new ClipBank(.53f);
    [SerializeField] private ClipBank rotationMotion=new ClipBank(.38f);
    [SerializeField,Range(.06f,.35f)] private float motionSilenceDelay=.12f;
    [SerializeField,Range(.05f,.3f)] private float motionFade=.09f;
    [SerializeField,Range(100,2500)] private float fullVolumeMouseSpeed=850f;

    [Header("Interface")]
    [SerializeField] private ClipBank uiClick=new ClipBank(.58f);
    [SerializeField] private ClipBank pageTurn=new ClipBank(.7f);
    [SerializeField] private ClipBank colorSelect=new ClipBank(.62f);
    [SerializeField] private ClipBank ready=new ClipBank(.7f);
    [SerializeField] private ClipBank resultAB=new ClipBank(.8f);
    [SerializeField] private ClipBank resultCD=new ClipBank(.72f);
    [SerializeField] private ClipBank resultEF=new ClipBank(.7f);
    [Header("Optional background (starts after first interaction)")]
    [SerializeField] private AudioClip ambience;
    [SerializeField] private AudioClip music;

    internal enum Cue { None, Grab, Fold, Unfold, Snap, Undo, NewSheet, Blocked,
        Click, Page, Color, Ready, ResultAB, ResultCD, ResultEF }
    internal enum MotionKind { Fold, Open, Rotate }
    private readonly System.Random random=new System.Random();
    private const int Voices=5;
    private readonly AudioSource[] shots=new AudioSource[Voices];
    private readonly float[] shotStarted=new float[Voices];
    private readonly float[] shotGain=new float[Voices];
    private readonly bool[] shotIsUI=new bool[Voices];
    private GameObject soundRoot;
    private AudioSource motionSource,ambientSource,musicSource;
    private bool userInteracted;
    private float lastMotion=-100, nextMotion=-100, motionGain, wantedGain;
    private MotionKind lastMotionKind;
    private float lastSnap=-100,lastBlocked=-100;
    private bool snapEngaged,snapLocked;
    private string snapLabel;
    private Quaternion previousRotation;

    private void Awake()
    {
        soundRoot=new GameObject("Origami Audio (runtime)");
        soundRoot.transform.SetParent(transform,false);
        for(int i=0;i<Voices;i++)shots[i]=CreateSource();
        motionSource=CreateSource();
        ambientSource=CreateSource();
        musicSource=CreateSource();
        previousRotation=transform.rotation;
    }

    private AudioSource CreateSource()
    {
        var source=soundRoot.AddComponent<AudioSource>();
        source.playOnAwake=false;
        source.spatialBlend=0;
        source.loop=false;
        source.dopplerLevel=0;
        return source;
    }

    // The Web player needs a real interaction before audio playback.
    internal void Interact()
    {
        if(!isActiveAndEnabled||!soundRoot)return;
        userInteracted=true;
        EnsureBackground(ambientSource,ambience,ambientVolume);
        EnsureBackground(musicSource,music,musicVolume);
    }
    private void EnsureBackground(AudioSource source,AudioClip clip,float volume)
    {
        if(!source)return;
        source.volume=masterVolume*volume;
        if(!clip||volume<=0||masterVolume<=0)
        {if(source.isPlaying)source.Stop();return;}
        if(source.clip!=clip){source.Stop();source.clip=clip;}
        source.loop=true;
        if(!source.isPlaying)source.Play();
    }

    internal void Play(Cue cue)
    {
        if(!isActiveAndEnabled||!soundRoot)return;
        Interact();
        if(cue==Cue.None)return;
        ClipBank bank=Bank(cue);
        if(cue==Cue.Blocked)
        {
            if(Time.unscaledTime-lastBlocked<.55f)return;
            lastBlocked=Time.unscaledTime;
        }
        AudioClip clip=bank?.Pick(random);
        if(!clip)
        {
            bank=Fallback(cue);clip=bank?.Pick(random);
        }
        if(!clip||bank.volume<=0||masterVolume<=0)return;
        bool ui=cue==Cue.Click||cue==Cue.Page||cue==Cue.Color||cue==Cue.Ready||
            cue==Cue.ResultAB||cue==Cue.ResultCD||cue==Cue.ResultEF;
        // Bound polyphony. Reuse an idle voice, otherwise replace the oldest.
        int voice=0;
        for(int i=0;i<Voices;i++)
        {
            if(!shots[i].isPlaying){voice=i;break;}
            if(shotStarted[i]<shotStarted[voice])voice=i;
        }
        var source=shots[voice];
        source.Stop();source.clip=clip;
        source.pitch=RandomPitch();
        shotGain[voice]=Mathf.Clamp01(bank.volume*(.93f+(float)random.NextDouble()*.07f));
        shotIsUI[voice]=ui;
        source.volume=masterVolume*(ui?uiVolume:paperVolume)*shotGain[voice];
        shotStarted[voice]=Time.unscaledTime;
        source.Play();
    }

    private ClipBank Bank(Cue cue)
    {
        switch(cue)
        {
            case Cue.Grab:return grab;
            case Cue.Fold:return foldCommit;
            case Cue.Unfold:return unfoldCommit;
            case Cue.Snap:return snap;
            case Cue.Undo:return undo;
            case Cue.NewSheet:return newSheet;
            case Cue.Blocked:return blocked;
            case Cue.Click:return uiClick;
            case Cue.Page:return pageTurn;
            case Cue.Color:return colorSelect;
            case Cue.Ready:return ready;
            case Cue.ResultAB:return resultAB;
            case Cue.ResultCD:return resultCD;
            case Cue.ResultEF:return resultEF;
            default:return null;
        }
    }
    private ClipBank Fallback(Cue cue)
    {
        switch(cue)
        {
            case Cue.Unfold:return foldCommit;
            case Cue.Page:case Cue.Color:return uiClick;
            case Cue.ResultAB:case Cue.ResultEF:return resultCD;
            default:return null;
        }
    }

    private float RandomPitch()=>1f+((float)random.NextDouble()*2f-1f)*pitchVariation;

    internal void BeginGesture()
    {
        snapEngaged=false;snapLocked=false;snapLabel=null;
        Play(Cue.Grab);
    }
    internal void EndGesture()
    {
        lastMotion=-100;wantedGain=0;
        snapEngaged=false;snapLocked=false;snapLabel=null;
    }
    internal void NotifySnap(bool engaged,string label,bool targetLocked)
    {
        if(!isActiveAndEnabled)return;
        bool changed=engaged&&(!snapEngaged||label!=snapLabel||(targetLocked&&!snapLocked));
        snapEngaged=engaged;snapLabel=label;snapLocked=targetLocked;
        if(changed&&Time.unscaledTime-lastSnap>.17f)
        {lastSnap=Time.unscaledTime;Play(Cue.Snap);}
    }

    internal void Motion(MotionKind kind)
    {
        if(!isActiveAndEnabled||!motionSource)return;
        Interact();
        float speed=Mouse.current!=null?Mouse.current.delta.ReadValue().magnitude/
            Mathf.Max(.008f,Time.unscaledDeltaTime):fullVolumeMouseSpeed*.4f;
        float intensity=Mathf.Lerp(.20f,1f,Mathf.Clamp01(speed/fullVolumeMouseSpeed));
        ClipBank bank=kind==MotionKind.Rotate?rotationMotion:kind==MotionKind.Open?openingMotion:foldingMotion;
        // Empty motion banks are simply silent, except opening may use the general fold rustle.
        if(kind==MotionKind.Open&&(bank==null||bank.clips==null||Array.TrueForAll(bank.clips,c=>!c)))bank=foldingMotion;
        if(bank==null||bank.volume<=0||masterVolume<=0||paperVolume<=0)return;
        if(kind!=lastMotionKind&&motionSource.isPlaying)
        {
            motionSource.Stop();motionGain=0;nextMotion=-100;
        }
        lastMotionKind=kind;
        lastMotion=Time.unscaledTime;wantedGain=bank.volume*intensity;
        if(motionSource.isPlaying||Time.unscaledTime<nextMotion)return;
        AudioClip clip=bank.Pick(random);
        if(!clip){nextMotion=Time.unscaledTime+.15f;return;}
        motionSource.clip=clip;motionSource.pitch=RandomPitch();
        motionSource.volume=masterVolume*paperVolume*motionGain;
        motionSource.Play();
        nextMotion=Time.unscaledTime+.07f;
    }
    internal void Commit(bool unfolding)
    {
        EndGesture();Play(unfolding?Cue.Unfold:Cue.Fold);
    }
    internal void Result(string grade)
    {
        EndGesture();
        Play(Cue.Ready);
        Play(grade=="A"||grade=="B"?Cue.ResultAB:grade=="C"||grade=="D"?Cue.ResultCD:Cue.ResultEF);
    }

    private void LateUpdate()
    {
        if(!soundRoot)return;
        var mouse=Mouse.current;
        Quaternion rotation=transform.rotation;
        // Only a real MMB rotation of the paper makes sound, not orbiting the camera.
        if(mouse!=null&&mouse.middleButton.isPressed&&Quaternion.Angle(previousRotation,rotation)>.08f)
            Motion(MotionKind.Rotate);
        previousRotation=rotation;
        bool active=Time.unscaledTime-lastMotion<=motionSilenceDelay;
        float targetGain=active?wantedGain:0;
        motionGain=Mathf.MoveTowards(motionGain,targetGain,Time.unscaledDeltaTime/Mathf.Max(.01f,motionFade));
        motionSource.volume=masterVolume*paperVolume*motionGain;
        if(!active&&motionGain<.001f&&motionSource.isPlaying)motionSource.Stop();
        for(int i=0;i<Voices;i++)
            shots[i].volume=masterVolume*(shotIsUI[i]?uiVolume:paperVolume)*shotGain[i];
        if(userInteracted)
        {
            ambientSource.volume=masterVolume*ambientVolume;
            musicSource.volume=masterVolume*musicVolume;
        }
    }
    private void OnApplicationFocus(bool focus)
    {
        if(!focus)
        {
            EndGesture();motionGain=0;
            if(motionSource)motionSource.Stop();
            if(ambientSource)ambientSource.Stop();
            if(musicSource)musicSource.Stop();
            foreach(var s in shots)if(s)s.Stop();
        }
    }
    private void OnDisable()
    {
        EndGesture();motionGain=0;userInteracted=false;
        if(soundRoot)soundRoot.SetActive(false);
    }
    private void OnEnable()
    {
        previousRotation=transform.rotation;
        if(soundRoot)soundRoot.SetActive(true);
    }
    private void OnDestroy(){if(soundRoot)Destroy(soundRoot);}
}
