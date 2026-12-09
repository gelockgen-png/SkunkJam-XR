using System.Runtime.InteropServices;
using CardboardXR.Stereo;
using UnityEngine;

namespace CardboardXR.Demos
{
    // The core owns profiles and thermal state across scene transitions.
    public sealed class SkunkJamRuntime : MonoBehaviour
    {
        static readonly string[] Profiles={"Cool","Balanced","Quality"};
        static readonly string[] ThermalNames={"Nominal","Fair","Serious","Critical"};
        public static SkunkJamRuntime Instance {get;private set;}
        public int Profile {get;private set;}=1;
        public string ProfileName=>Profiles[Profile];
        public float FPS {get;private set;}
        public string ThermalLabel=>ThermalNames[Mathf.Clamp(thermal,0,3)];
        public bool Occlusion {get;private set;}=false;
        public bool DepthBudgetAvailable=>!throttled&&Profile!=0;
        public bool NativeScanActive {get;set;}
        int thermal, applied=-1;
        float nextCheck, accumulated, coolSince=-1;
        bool throttled;
        int frames;
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int SkunkJamThermalState();
#endif
        void Awake()
        {
            Instance=this;
            Profile=Mathf.Clamp(PlayerPrefs.GetInt("SkunkJam.Profile",1),0,2);
            Occlusion=PlayerPrefs.GetInt("SkunkJam.V006.Occlusion",0)!=0;
        }
        void Start()
        {
            CoreServices.Instance?.Passthrough.SetDepthEnabled(Occlusion);
            Apply();
        }
        public void RefreshProfile(){applied=-1;Apply();}
        public void CycleProfile()
        {
            Profile=(Profile+1)%3;PlayerPrefs.SetInt("SkunkJam.Profile",Profile);RefreshProfile();
        }
        public void ToggleOcclusion()
        {
            Occlusion=!Occlusion;PlayerPrefs.SetInt("SkunkJam.V006.Occlusion",Occlusion?1:0);
            CoreServices.Instance?.Passthrough.SetDepthEnabled(Occlusion);
        }
        void Apply()
        {
            var core=CoreServices.Instance;
            if(core==null||NativeScanActive)return;
            int effective=throttled?0:Profile;
            if(applied==effective)return;
            applied=effective;
            int fps=effective==0?30:60;
            float scale=effective==0?0.65f:effective==1?0.85f:1f;
            core.Rig.SetSkunkJamQuality(fps,scale);
            core.Passthrough.SetTextureHeight(effective==0?480:effective==1?720:900);
            core.HandTracker.SetSkunkJamRate(effective==0?15:effective==1?24:30);
            Debug.Log($"[SkunkJam] Effective profile {Profiles[effective]}, target {fps} fps, eye scale {scale}");
        }
        void Update()
        {
            accumulated+=Time.unscaledDeltaTime;frames++;
            if(accumulated>=0.8f){FPS=frames/accumulated;frames=0;accumulated=0;}
            if(NativeScanActive||Time.unscaledTime<nextCheck)return;
            nextCheck=Time.unscaledTime+2f;
#if UNITY_IOS && !UNITY_EDITOR
            thermal=Mathf.Clamp(SkunkJamThermalState(),0,3);
#endif
            if(thermal>=2){throttled=true;coolSince=-1;}
            else if(throttled)
            {
                if(coolSince<0)coolSince=Time.unscaledTime;
                if(Time.unscaledTime-coolSince>=30f)throttled=false;
            }
            Apply();
            var core=CoreServices.Instance;
            if(core!=null)core.HandTracker.SetSkunkJamRate(throttled||Profile==0?15:Profile==1?24:30);
        }
        void OnDestroy(){if(Instance==this)Instance=null;}
    }
}
