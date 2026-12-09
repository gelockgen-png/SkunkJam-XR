using CardboardXR.Interaction;
using CardboardXR.Stereo;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace CardboardXR.Hands
{
    // UI selection is separate from physical grabbing. No release-aim requirement,
    // no simultaneous poke detector, and no finger-axis laser. Each gesture can
    // activate at most one control. Default is look + pinch; hand aim is explicit.
    [DefaultExecutionOrder(-110)]
    public class HandInteractorRig : MonoBehaviour, IXRInputButtonReader
    {
        // How far back a pinch takes its aim from, in seconds: before the fingers started closing.
        const float k_AimLookbackSeconds = 0.2f;
        const float k_AimHistorySeconds = 0.5f;
        // How quickly the ray eases back onto the hand after a pinch: the time constant, in seconds.
        const float k_AimReturnSeconds = 0.1f;

        [SerializeField] HandTracker m_Tracker;
        [SerializeField] HandSubsystemFeed m_Feed;
        [Tooltip("The head's gaze pointer: it aims at UI and surfaces, and a pinch clicks what it's on.")]
        [SerializeField] GazePointer m_Gaze;
        [SerializeField] NearFarInteractor m_Interactor;
        [Tooltip("The interactor's casters and attach point, kept between the thumb and index fingertips.")]
        [SerializeField] Transform m_HandPoint;
        [Tooltip("How long the hand can be lost, in seconds, before a pinch counts as let go. Short: " +
                 "leaving the camera's view is how a hand usually ends up letting go of something.")]
        [SerializeField] float m_LostSeconds = 0.25f;

        static bool s_HandAim;
        static bool s_ModeLoaded;
        static int s_ModeRevision;
        public static bool HandAimEnabled=>s_HandAim;
        public static void ToggleAimMode()
        {
            s_HandAim=!s_HandAim;s_ModeLoaded=true;s_ModeRevision++;
            PlayerPrefs.SetInt("SkunkJam.V006.HandAim",s_HandAim?1:0);
            Guard(.35f);
        }
        public static float InteractionUntil {get;private set;}
        public static bool Interacting=>Time.unscaledTime<InteractionUntil;
        public static void Guard(float seconds=.45f){InteractionUntil=Mathf.Max(InteractionUntil,Time.unscaledTime+seconds);}
        float m_LastSeen=-100f,m_LastFresh=-100f,m_LastClick=-100f;
        int m_LastResult=-1,m_ModeRevision=-1,m_OpenSamples,m_CloseSamples;
        bool m_Armed,m_Pinched,m_Grabbing,m_Claimed,m_FilterReady;
        int m_PinchFrame=-1,m_ReleaseFrame=-1;
        Vector3 m_FilteredPoint,m_LocalAim=Vector3.forward;
        bool m_AimReady;
        UnityEngine.UI.Button m_Hover,m_Candidate;
        Ray m_HoverRay,m_CandidateRay;
        float m_HoverAt=-100f,m_LastAssist=-100f;
        public bool IsPinching=>m_Pinched;
        public bool IsActive=>m_Interactor!=null&&m_Interactor.gameObject.activeSelf;
        public bool HasGrabTarget=>FindGrabbable()!=null;

        void Awake()
        {
            if(!s_ModeLoaded){s_HandAim=PlayerPrefs.GetInt("SkunkJam.V006.HandAim",0)!=0;s_ModeLoaded=true;}
        }
        void ResetUi()
        {
            m_Armed=false;m_OpenSamples=m_CloseSamples=0;m_Hover=m_Candidate=null;m_HoverAt=-100f;m_AimReady=false;
            if(m_Gaze!=null)m_Gaze.HandAimOverride=null;
        }
        void OnDisable()
        {
            EndPinch();ResetUi();m_FilterReady=false;m_LastResult=-1;
            if(m_Interactor!=null)m_Interactor.gameObject.SetActive(false);
        }
        void Update()
        {
            float now=Time.unscaledTime;
            bool tracked=m_Tracker.IsTracking;
            bool fresh=tracked&&m_Tracker.ResultCount!=m_LastResult;
            if(fresh){m_LastResult=m_Tracker.ResultCount;m_LastFresh=now;}
            bool usable=tracked&&now-m_LastFresh<.22f&&m_Tracker.Presence>=.50f;
            if(m_ModeRevision!=s_ModeRevision){m_ModeRevision=s_ModeRevision;ResetUi();}
            if(usable)
            {
                m_LastSeen=now;
                var raw=m_Tracker.PinchPoint;
                if(!m_FilterReady){m_FilteredPoint=raw;m_FilterReady=true;}
                float dt=Mathf.Max(.001f,Time.unscaledDeltaTime);
                float speed=Vector3.Distance(raw,m_FilteredPoint)/dt;
                m_FilteredPoint=Vector3.Lerp(m_FilteredPoint,raw,1-Mathf.Exp(-dt*Mathf.Lerp(13,35,Mathf.Clamp01(speed/1.5f))));
                var direction=m_FilteredPoint-m_Gaze.transform.position;
                if(direction.sqrMagnitude>.001f)m_HandPoint.SetPositionAndRotation(m_FilteredPoint,Quaternion.LookRotation(direction,m_Gaze.transform.up));
            }
            bool hasHand=now-m_LastSeen<=m_LostSeconds;
            if(m_Interactor.gameObject.activeSelf!=hasHand)m_Interactor.gameObject.SetActive(hasHand);
            if(!usable)
            {
                // A single missed frame does not release a held object or rearm a click.
                if(now-m_LastFresh>.18f||!hasHand){ResetUi();m_FilterReady=false;}
                if(!hasHand)EndPinch();
                return;
            }
            if(m_Gaze.PhysicalPointerBusy)return;
            if(fresh)
            {
                float ratio=m_Tracker.PinchRatio, gap=m_Tracker.PinchDistance;
                ClassifyPinch(ratio,gap,m_Tracker.ShapeFits,m_Feed.IsPinching,m_Tracker.EdgeDistance,out bool strong,out bool closed,out bool open);
                if(open)
                {
                    m_CloseSamples=0;m_Candidate=null;
                    if(++m_OpenSamples>=2){m_Armed=true;EndPinch();}
                }
                else if(closed)
                {
                    m_OpenSamples=0;
                    if(m_CloseSamples++==0)
                    {
                        m_Candidate=now-m_HoverAt<=.22f?m_Hover:null;
                        m_CandidateRay=m_HoverRay;
                    }
                    if(m_Armed&&!m_Pinched&&(strong||m_CloseSamples>=2)&&now-m_LastClick>=.24f)
                    {
                        m_Armed=false;m_Pinched=true;m_PinchFrame=Time.frameCount;
                        if(SettingsSummoner.TryConsumeHandPinch(m_Tracker.PinchPoint)){m_LastClick=now;Guard(.45f);}
                        else if(m_Candidate!=null&&m_Gaze.TryHandClick(m_CandidateRay,m_Candidate))
                        {m_LastClick=now;Guard(.35f);Debug.Log("[Hands] UI pinch confirmed");}
                        else if(m_Candidate==null)
                        {
                            // Keep existing demo gestures/grabs, but never let a missed UI
                            // selection fall through to an unrelated head-gaze button.
                            var previous=m_Gaze.RayOverride;
                            try
                            {
                                m_Gaze.RayOverride=CurrentAim();m_Gaze.UpdateGaze();
                                if(m_Gaze.Target!=null&&m_Gaze.Target.GetComponentInParent<UnityEngine.UI.Selectable>()!=null){}
                                else if(FindGrabbable()!=null)m_Grabbing=true;
                                else if(!SettingsSummoner.IsPanelOpen&&PinchRouter.Handler!=null)
                                    m_Claimed=PinchRouter.Begin(PinchSource.Hand,m_Gaze,false)==PinchRoute.Demo;
                            }
                            finally{m_Gaze.RayOverride=previous;m_Gaze.UpdateGaze();}
                        }
                    }
                }
                else {m_OpenSamples=0;if(!m_Pinched)m_CloseSamples=0;}
                if(!closed&&!m_Pinched)UpdateHandAim();
            }
            if(!m_Pinched&&m_CloseSamples==0)UpdateHover(now);
            else if(m_Candidate!=null&&s_HandAim)m_Gaze.HandAimOverride=m_CandidateRay;
        }

        public static void ClassifyPinch(float ratio,float gap,bool shape,bool feed,float edge,out bool strong,out bool closed,out bool open)
        {
            strong=ratio<=.34f||(shape&&gap<=.032f&&ratio<.82f);
            closed=strong||ratio<=.48f||(shape&&gap<=.047f&&ratio<1.05f)||(feed&&ratio<.72f);
            open=ratio>=.88f||(shape&&gap>=.072f&&ratio>=.60f);
            if(float.IsNaN(ratio)||float.IsInfinity(ratio)||edge<.015f){strong=false;closed=false;open=false;return;}
            if(open){strong=false;closed=false;}
        }
        public static void VerifyGestureRules()
        {
            void Check(float ratio,float gap,bool shape,bool feed,float edge,bool expectedStrong,bool expectedClosed,bool expectedOpen)
            {
                ClassifyPinch(ratio,gap,shape,feed,edge,out var strong,out var closed,out var open);
                if(strong!=expectedStrong||closed!=expectedClosed||open!=expectedOpen)throw new System.InvalidOperationException("Gesture classification regression: "+ratio);
            }
            Check(.25f,.025f,true,false,.1f,true,true,false);
            Check(.43f,.08f,false,false,.1f,false,true,false);
            Check(.96f,.025f,true,true,.1f,false,false,true);
            Check(.60f,.09f,true,false,.1f,false,false,true);
            Check(.25f,.02f,true,true,.005f,false,false,false);
            Check(.65f,.08f,false,false,.1f,false,false,false);
            Check(.76f,.025f,false,true,.1f,false,false,false);
            Check(float.NaN,.025f,true,true,.1f,false,false,false);
        }

        Ray CurrentAim()
        {
            var eyes=m_Gaze.transform;
            return new Ray(eyes.position,s_HandAim&&m_AimReady?eyes.TransformDirection(m_LocalAim):eyes.forward);
        }
        void UpdateHandAim()
        {
            if(!s_HandAim){m_AimReady=false;return;}
            var eyes=m_Gaze.transform;
            // Use the ray from the camera/eyes through the index tip, not the
            // short, noisy bone axis. Work in head coordinates to avoid world drift.
            var delta=eyes.InverseTransformPoint(m_Tracker.Joints[8]);
            if(delta.z<=.10f)return;
            var raw=delta.normalized;
            if(!m_AimReady){m_LocalAim=raw;m_AimReady=true;return;}
            float error=Vector3.Angle(m_LocalAim,raw);
            if(error<.35f)return;
            m_LocalAim=Vector3.Slerp(m_LocalAim,raw,Mathf.Lerp(.24f,.78f,Mathf.Clamp01(error/8f))).normalized;
        }
        void UpdateHover(float now)
        {
            var ray=CurrentAim();
            if(s_HandAim&&!m_AimReady){m_Gaze.HandAimOverride=null;return;}
            UnityEngine.UI.Button best=null;
            Ray bestRay=ray;
            // Exact hits always win. Only assist an empty gap, never jump from
            // one directly hit button to its neighbour.
            if(!m_Gaze.TryAimButton(ray,out best))
            {
                best=null;
                var eyes=m_Gaze.transform;
                // Only retain a previously highlighted target through a small empty gap.
                if(m_Hover!=null&&Vector3.Angle(ray.direction,m_HoverRay.direction)<(s_HandAim?1.7f:1.0f)&&m_Gaze.TryAimButton(m_HoverRay,out var retained)&&retained==m_Hover)
                {best=retained;bestRay=m_HoverRay;}
                float radius=s_HandAim?1.35f:.85f;
                bool search=now-m_LastAssist>=.033f;
                if(search)m_LastAssist=now;
                for(int ring=1;search&&ring<=2&&best==null;ring++)
                {
                    float r=Mathf.Tan(radius*ring*.5f*Mathf.Deg2Rad);
                    UnityEngine.UI.Button first=null;Ray firstRay=ray;bool ambiguous=false;
                    for(int i=0;i<8;i++)
                    {
                        float a=i*Mathf.PI*.25f;
                        var test=new Ray(ray.origin,(ray.direction+eyes.right*(Mathf.Cos(a)*r)+eyes.up*(Mathf.Sin(a)*r)).normalized);
                        if(!m_Gaze.TryAimButton(test,out var hit))continue;
                        if(first==null){first=hit;firstRay=test;}else if(first!=hit){ambiguous=true;break;}
                    }
                    if(ambiguous)break;
                    if(first!=null){best=first;bestRay=firstRay;}
                }
            }
            m_Hover=best;m_HoverRay=bestRay;m_HoverAt=now;
            m_Gaze.HandAimOverride=s_HandAim||best!=null?bestRay:(Ray?)null;
            if(best!=null)Guard(.12f);
        }
        void EndPinch()
        {
            if(m_Pinched)m_ReleaseFrame=Time.frameCount;
            m_Pinched=false;m_Grabbing=false;m_Candidate=null;
            if(m_Claimed){m_Claimed=false;PinchRouter.End();}
        }

        // What the interactor is on that could be picked up, or null. The hovers are the interaction
        // manager's from the frame before, a sixtieth of a second the hand barely moves in.
        XRGrabInteractable FindGrabbable()
        {
            if (!IsActive)
                return null;
            var hovered = m_Interactor.interactablesHovered;
            for (var i = 0; i < hovered.Count; i++)
            {
                if (hovered[i] is XRGrabInteractable grabbable)
                    return grabbable;
            }
            return null;
        }

        // The interactor's select input: a pinch, but only one that found something to take. A pinch
        // anywhere else has already gone to the gaze, and XRI must not select as well.
        public bool ReadIsPerformed() => m_Pinched && m_Grabbing;

        public bool ReadWasPerformedThisFrame() => m_PinchFrame == Time.frameCount && m_Grabbing;

        public bool ReadWasCompletedThisFrame() => m_ReleaseFrame == Time.frameCount;

        public float ReadValue() => m_Pinched && m_Grabbing ? 1f : 0f;

        public bool TryReadValue(out float value)
        {
            value = ReadValue();
            return true;
        }
    }
}
