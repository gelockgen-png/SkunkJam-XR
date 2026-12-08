using CardboardXR.Interaction;
using CardboardXR.Stereo;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace CardboardXR.Hands
{
    // Two ways to reach things that never overlap: the head looks at UI and at surfaces and a pinch
    // clicks them, while things to pick up are taken by the hand — beside them, or along the line from
    // the eyes through the point between the thumb and index fingertips. A pinch never clicks what it
    // could pick up, and never picks up what it clicks; PinchRouter decides which, and a button under
    // the gaze comes first.
    // Every frame, before XRI's interaction manager (XRInteractionUpdateOrder.k_InteractionManager,
    // −105), this puts the interactor's point between the fingertips, facing along that line, which
    // both its casters and its attach controller use: a near sphere for what's beside the fingers, a
    // far ray for what's out of reach, and what's held follows the hand.
    // Closing the fingers moves the point between them, and with it the ray, by a median 5.6 degrees
    // on the phone, so a pinch aims with the ray from k_AimLookbackSeconds before it (AimHistory) and
    // keeps that turn while it holds something, easing back when the fingers open.
    // A brief loss keeps the pinch, so tracking flickers don't drop what's being carried; after
    // m_LostSeconds the interactor turns off, which lets go. That grace is short, because a hand
    // holding something sits close to the camera, where its 68 by 42 degrees see a window only about
    // 27 by 15 cm across: carrying a cube, the hand leaves the view far more often than it opens, so
    // leaving the view has to let go promptly. Put it on the XR Origin. Logs [Hands].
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

        readonly AimHistory m_Aims = new(k_AimHistorySeconds);
        float m_LastSeen = float.NegativeInfinity;
        bool m_Pinched;
        float m_PinchSince = -1f;
        float m_LastTouch = -100f;
        bool m_TouchLatched;
        UnityEngine.UI.Button m_TouchCandidate, m_TouchApproach;
        float m_TouchSince;
        int m_TouchResult=-1;
        int m_TouchSamples;
        int m_LastTouchTrackingResult=-1;
        Vector3 m_FilteredPoint;
        bool m_FilterReady;
        UnityEngine.UI.Selectable m_Hover, m_PressedControl;
        float m_HoverSince, m_ControlDown, m_BlockUntil;
        bool m_Armed;
        Ray m_LastAim;
        LineRenderer m_UiRay;
        Material m_UiRayMaterial;
        Vector3 m_HitPoint;
        int m_LastAimResult=-1;
        public static float InteractionUntil {get;private set;}
        public static bool Interacting=>Time.unscaledTime<InteractionUntil;
        public static void Guard(float seconds=.45f){InteractionUntil=Mathf.Max(InteractionUntil,Time.unscaledTime+seconds);}
        // Whether this pinch took hold of something, rather than clicking.
        bool m_Grabbing;
        // Whether a demo claimed this pinch (PinchRouter.Handler), rather than it clicking.
        bool m_Claimed;
        int m_PinchFrame = -1;
        int m_ReleaseFrame = -1;
        // How the ray is turned from the hand's line: at a pinch, back onto the line from before it.
        Quaternion m_AimTurn = Quaternion.identity;

        public bool IsPinching => m_Pinched;

        // Whether the hand is being tracked well enough to reach anything.
        public bool IsActive => m_Interactor != null && m_Interactor.gameObject.activeSelf;

        // Whether the interactor is on something that can be picked up, near or along the ray.
        public bool HasGrabTarget => FindGrabbable() != null;

        void OnDisable()
        {
            if(m_UiRay!=null)m_UiRay.enabled=false;
            EndPinch();
            m_Aims.Clear();
            m_AimTurn = Quaternion.identity;
            if (m_Interactor != null)
                m_Interactor.gameObject.SetActive(false);
        }

        void Update()
        {
            var now = Time.unscaledTime;
            var tracked = m_Tracker.IsTracking;
            if (tracked)
            {
                m_LastSeen = now;
                var eyes = m_Gaze.transform;
                var raw = m_Tracker.PinchPoint;
                if (!m_FilterReady) { m_FilteredPoint = raw; m_FilterReady = true; }
                var speed = Vector3.Distance(raw, m_FilteredPoint) / Mathf.Max(0.001f, Time.unscaledDeltaTime);
                m_FilteredPoint = Vector3.Lerp(m_FilteredPoint, raw, 1f - Mathf.Exp(-Time.unscaledDeltaTime * Mathf.Lerp(13f, 35f, Mathf.Clamp01(speed / 1.5f))));
                var fingertips = m_FilteredPoint;
                var line = new Ray(fingertips, fingertips - eyes.position);
                m_Aims.Add(now, line);
                if (!m_Pinched)
                    m_AimTurn = Quaternion.Slerp(m_AimTurn, Quaternion.identity,
                        1f - Mathf.Exp(-Time.unscaledDeltaTime / k_AimReturnSeconds));
                m_HandPoint.SetPositionAndRotation(fingertips,
                    m_AimTurn * Quaternion.LookRotation(line.direction, eyes.up));
            }

            // Picking things up needs a hand, so the interactor only runs while there is one.
            var hasHand = now - m_LastSeen <= m_LostSeconds;
            if (m_Interactor.gameObject.activeSelf != hasHand)
                m_Interactor.gameObject.SetActive(hasHand);
            if (!hasHand)
            {
                EndPinch();
                m_Aims.Clear();
                m_FilterReady = false;
                m_TouchCandidate = null;m_TouchApproach=null;
                m_TouchLatched = false;
                m_PinchSince = -1f;
                m_Armed=false;m_PressedControl=null;m_Hover=null;m_LastAimResult=-1;if(m_UiRay!=null)m_UiRay.enabled=false;
                return;
            }
            if (tracked)
            {
                UpdateHover(now);
                UpdateTouch(now);
                UpdatePinch(now);
            }
            else { m_TouchCandidate = null;m_TouchApproach=null; m_PinchSince = -1f; m_PressedControl=null;m_Armed=false;m_Hover=null;if(m_UiRay!=null)m_UiRay.enabled=false; }
        }

        void UpdateHover(float now)
        {
            if(m_Feed.IsPinching||m_Tracker.ResultCount==m_LastAimResult)return;
            m_LastAimResult=m_Tracker.ResultCount;
            var joints=m_Tracker.Joints;
            // Index-directed ray, independent of the headset's gaze.
            var direction=(joints[8]-joints[5]).normalized;
            if(direction.sqrMagnitude<.5f||m_Tracker.Presence<.65f){m_Hover=null;DrawAim(false);return;}
            var raw=new Ray(joints[8],direction);
            m_LastAim=m_LastAim.direction.sqrMagnitude<.5f?raw:new Ray(raw.origin,Vector3.Slerp(m_LastAim.direction,direction,.5f));
            var previous=m_Gaze.RayOverride;
            try
            {
                m_Gaze.RayOverride=m_LastAim;m_Gaze.UpdateGaze();
                var target=m_Gaze.Target!=null?m_Gaze.Target.GetComponentInParent<UnityEngine.UI.Selectable>():null;
                if(target!=null&&(!target.IsInteractable()||!target.isActiveAndEnabled))target=null;
                if(target!=m_Hover){m_Hover=target;m_HoverSince=now;}
                if(target!=null){Guard(.22f);m_HitPoint=m_LastAim.GetPoint(m_Gaze.TargetDistance);}
                DrawAim(target!=null);
            }
            finally{m_Gaze.RayOverride=previous;m_Gaze.UpdateGaze();}
        }

        void DrawAim(bool visible)
        {
            if(m_UiRay==null&&visible)
            {
                var shader=Shader.Find("Universal Render Pipeline/Unlit");
                if(shader==null||!shader.isSupported)return;
                var go=new GameObject("Spatial pointing ray");go.transform.SetParent(transform,false);
                m_UiRay=go.AddComponent<LineRenderer>();m_UiRay.useWorldSpace=true;m_UiRay.positionCount=2;
                m_UiRay.startWidth=.0028f;m_UiRay.endWidth=.0012f;
                m_UiRayMaterial=new Material(shader);m_UiRayMaterial.color=new Color(.38f,.77f,1f);
                m_UiRay.sharedMaterial=m_UiRayMaterial;m_UiRay.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            if(m_UiRay==null)return;
            m_UiRay.enabled=visible;
            if(visible){m_UiRay.SetPosition(0,m_LastAim.origin);m_UiRay.SetPosition(1,m_HitPoint);}
        }
        void OnDestroy(){if(m_UiRayMaterial!=null)Destroy(m_UiRayMaterial);}

        // Near touch uses the tracked index tip and the actual world-space UI geometry.
        // Require a short dwell and withdrawal; never use a stale hand to activate.
        void UpdateTouch(float now)
        {
            if(m_Tracker.ResultCount==m_LastTouchTrackingResult)return;
            m_LastTouchTrackingResult=m_Tracker.ResultCount;
            var j = m_Tracker.Joints;
            if (now<m_BlockUntil || !m_Armed || m_Feed.IsPinching || m_Pinched || !m_Tracker.ShapeFits || m_Tracker.Presence < 0.65f ||
                Vector3.Distance(j[8], j[5]) < 0.045f)
            { m_TouchCandidate = null; m_TouchSamples=0; return; }
            var dir = (j[8] - j[6]).normalized;
            if (dir.sqrMagnitude < 0.5f) return;
            var ray = new Ray(j[8] - dir * 0.015f, dir);
            var button=FindButton(ray,.085f,out float distance);
            if(button==null||distance>.045f)
            {
                m_TouchLatched=false;m_TouchApproach=button;m_TouchCandidate=null;m_TouchSamples=0;return;
            }
            if(distance>.026f||m_TouchApproach!=button||m_TouchLatched)return;
            if (button != m_TouchCandidate)
            { m_TouchCandidate = button; m_TouchSince = now; m_TouchSamples=1; m_TouchResult=m_Tracker.ResultCount; return; }
            if(m_TouchResult!=m_Tracker.ResultCount){m_TouchSamples++;m_TouchResult=m_Tracker.ResultCount;}
            if (m_TouchLatched || m_TouchSamples<2 || now - m_TouchSince < 0.10f || now - m_LastTouch < 0.50f) return;
            m_TouchLatched = true;
            m_LastTouch = now;m_BlockUntil=now+.50f;Guard(.50f);
            // Use the same UI pointer event path as an ordinary gaze click, including state feedback.
            var previous=m_Gaze.RayOverride;
            try
            {
                m_Gaze.RayOverride=ray; m_Gaze.UpdateGaze();
                if(m_Gaze.Target!=null && m_Gaze.Target.GetComponentInParent<UnityEngine.UI.Button>()==button)
                {m_Gaze.TriggerDown();m_Gaze.TriggerUp();}
            }
            finally{m_Gaze.RayOverride=previous;m_Gaze.UpdateGaze();}
        }

        static UnityEngine.UI.Button FindButton(Ray ray, float maxDistance,out float hitDistance)
        {
            UnityEngine.UI.Button best = null;
            foreach (var canvas in GazeCanvas.Active)
            {
                if (!canvas.Raycast(ray, maxDistance, out var hit, out var distance)) continue;
                var button = hit.GetComponentInParent<UnityEngine.UI.Button>();
                if (button == null || !button.IsInteractable() || !button.isActiveAndEnabled) continue;
                best = button; maxDistance = distance;
            }
            hitDistance=maxDistance;return best;
        }

        void UpdatePinch(float now)
        {
            bool pinched=m_Feed.IsPinching;
            if(!pinched)
            {
                m_PinchSince=-1f;
                if(m_Pinched)
                {
                    var control=m_PressedControl;m_PressedControl=null;
                    if(control!=null&&control==m_Hover&&control.IsInteractable()&&
                       now-m_ControlDown>=.07f&&now-m_ControlDown<1.5f)
                    {
                        var old=m_Gaze.RayOverride;
                        try
                        {
                            m_Gaze.RayOverride=m_LastAim;m_Gaze.UpdateGaze();
                            if(m_Gaze.Target!=null&&m_Gaze.Target.GetComponentInParent<UnityEngine.UI.Selectable>()==control)
                            {m_Gaze.TriggerDown();m_Gaze.TriggerUp();m_BlockUntil=now+.50f;Guard(.50f);}
                        }
                        finally{m_Gaze.RayOverride=old;m_Gaze.UpdateGaze();}
                    }
                    EndPinch();
                }
                m_Armed=true;
                return;
            }
            if(!m_Armed||m_Pinched||now<m_BlockUntil||m_LastAim.direction.sqrMagnitude<.5f)return;
            if(m_PinchSince<0)m_PinchSince=now;
            if(now-m_PinchSince<.08f||now-m_LastTouch<.50f)return;
            m_Pinched=true;m_PinchFrame=Time.frameCount;Guard(.3f);
            if(m_Hover!=null&&now-m_HoverSince>=.12f)
            {
                m_PressedControl=m_Hover;m_ControlDown=now;return;
            }
            if(SettingsSummoner.TryConsumeHandPinch(m_Tracker.PinchPoint)){m_BlockUntil=now+.55f;return;}
            // No head-gaze fallback. Missed hand aim cannot activate a nearby menu.
            var previous=m_Gaze.RayOverride;
            try
            {
                m_Gaze.RayOverride=m_LastAim;m_Gaze.UpdateGaze();
                if(m_Gaze.Target!=null&&m_Gaze.Target.GetComponentInParent<UnityEngine.UI.Selectable>()!=null)return;
                if(FindGrabbable()!=null)m_Grabbing=true;
                else if(!SettingsSummoner.IsPanelOpen&&PinchRouter.Handler!=null)
                {
                    var route=PinchRouter.Begin(PinchSource.Hand,m_Gaze,false);
                    m_Claimed=route==PinchRoute.Demo;
                }
            }
            finally{m_Gaze.RayOverride=previous;m_Gaze.UpdateGaze();}
        }

        void EndPinch()
        {
            if (m_Pinched)
                m_ReleaseFrame = Time.frameCount;
            m_Pinched = false;
            m_PressedControl=null;
            m_Grabbing = false;
            if (m_Claimed)
            {
                m_Claimed = false;
                PinchRouter.End();
            }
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
