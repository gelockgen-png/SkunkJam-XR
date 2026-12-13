using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Text;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace CardboardXR.Demos.HybridTracking
{
    // Experimental, opt-in LAN tracking. No camera frames are transmitted outside this demo.
    public sealed class HybridTrackingDemo : Demo
    {
        [Serializable] sealed class Meta
        {
            public bool cameraValid, calibrate, reset;
            public float fx, fy, cx, cy;
            public Vector3 origin, right, up, forward;
        }
        [Serializable] sealed class Reply
        {
            public bool valid, orientation, tag;
            public Vector3 pos, forward, up;
            public int calibrated, balls;
            public string source, message;
        }
        [Serializable] sealed class Imu { public uint seq; public float x, y, z, dt; }
        CoreServices core;
        ARCameraManager cameraManager;
        ArPoseSource ar;
        RectTransform panel;
        TMP_Text status;
        GameObject marker, orb;
        Material markerMat, orbMat;
        Texture2D frame;
        TouchScreenKeyboard keyboard;
        UdpClient imu;
        UnityWebRequest request;
        Coroutine loop;
        string host = "", detail = "Enter laptop IPv4 address, then Connect.";
        bool connected, calibrate, reset, havePos, haveRotation, round;
        float lastOptical = -100, lastImu = -100, lastTag = -100, roundEnd, rtt;
        float lastResponse = -100;
        Vector3 position;
        Quaternion rotation = Quaternion.identity;
        int score, best, misses, recoveries;
        bool wasFresh;
        uint seq;
        bool haveSeq;
        int calibrated, balls;
        string source = "NONE";
        float nextFrame;
        Pose lastWorld;
        bool haveWorld;
        const float Fresh = 0.35f;
        const float OrientationFresh = 0.35f;

        public override void OnDemoEnter(CoreServices services)
        {
            core = services;
            core.Placer.ObjectPrefab = null;
            cameraManager = FindFirstObjectByType<ARCameraManager>();
            ar = FindFirstObjectByType<ArPoseSource>();
            host = PlayerPrefs.GetString("HybridTrackingHost", "");
            best = PlayerPrefs.GetInt("HybridTrackingBest", 0);
            panel = WorldUi.Panel("Hybrid Lab", transform, new Vector2(520, 330), 1.3f);
            WorldUi.PlaceInFront(panel, core.Head, 1.3f, 10f);
            M3.Text("Title", panel, "SKUNKJAM / HYBRID TRACKING", M3Theme.Type.TitleLarge,
                new Vector2(0, 133), new Vector2(500, 40));
            status = M3.Text("Telemetry", panel, "", M3Theme.Type.BodyMedium,
                new Vector2(0, 35), new Vector2(500, 148));
            M3.Button("Address", panel, "Laptop IP", M3Button.Variant.Filled,
                new Vector2(-165, -66), EditHost, width: 150);
            M3.Button("Connect", panel, "Connect / stop", M3Button.Variant.Filled,
                new Vector2(12, -66), Toggle, width: 190);
            M3.Button("Cal", panel, "Calibrate", M3Button.Variant.Outlined,
                new Vector2(180, -66), () => { calibrate = true; detail = "Hold marker still in all cameras."; }, width: 140);
            M3.Button("Round", panel, "Start round", M3Button.Variant.Filled,
                new Vector2(-130, -125), StartRound, width: 190);
            M3.Button("Reset", panel, "Reset calibration", M3Button.Variant.Outlined,
                new Vector2(100, -125), () => { reset = true; havePos = haveRotation = false; lastOptical = lastTag = -100; }, width: 220);
            marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            marker.name = "Tracked test controller";
            marker.transform.SetParent(transform);
            marker.transform.localScale = new Vector3(.045f, .045f, .09f);
            Destroy(marker.GetComponent<Collider>());
            markerMat = MakeMat(new Color(.15f, .85f, 1));
            marker.GetComponent<Renderer>().material = markerMat;
            marker.SetActive(false);
            orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            orb.name = "Virtual touch target";
            orb.transform.SetParent(transform);
            orb.transform.localScale = Vector3.one * .12f;
            Destroy(orb.GetComponent<Collider>());
            orbMat = MakeMat(new Color(.5f, 1, .2f));
            orb.GetComponent<Renderer>().material = orbMat;
            orb.SetActive(false);
        }

        static Material MakeMat(Color color)
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            material.color = color;
            return material;
        }

        void EditHost()
        {
            if (connected) StopTracking();
            keyboard = TouchScreenKeyboard.Open(host, TouchScreenKeyboardType.URL, false, false, false, false, "Laptop IPv4 address");
        }
        bool PrivateAddress(string text)
        {
            if (!IPAddress.TryParse(text, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = ip.GetAddressBytes();
            return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] <= 31;
        }
        void Toggle()
        {
            if (connected) { StopTracking(); return; }
            if (!PrivateAddress(host)) { detail = "Enter a private LAN IPv4 address first."; return; }
            PlayerPrefs.SetString("HybridTrackingHost", host);
            try
            {
                imu = new UdpClient(8766);
                imu.Client.Blocking = false;
            }
            catch (Exception ex) { imu?.Close(); imu = null; detail = "IMU port unavailable: " + ex.Message; return; }
            connected = true;
            reset = true; // External world calibration is valid only for this AR session.
            haveSeq = havePos = haveRotation = haveWorld = false;
            lastOptical = lastTag = lastImu = lastResponse = -100;
            wasFresh = false;
            misses = recoveries = 0;
            loop = StartCoroutine(Stream());
        }
        void StopTracking()
        {
            connected = false;
            if (loop != null) StopCoroutine(loop);
            loop = null;
            request?.Abort();
            request?.Dispose();
            request = null;
            imu?.Close();
            imu = null;
            havePos = haveRotation = false;
            lastOptical = lastTag = lastImu = -100;
            round = false;
            if (orb != null) orb.SetActive(false);
            if (marker != null) marker.SetActive(false);
            detail = "Disconnected. No camera streaming.";
        }
        IEnumerator Stream()
        {
            while (connected)
            {
                if (Time.unscaledTime < nextFrame) { yield return null; continue; }
                nextFrame = Time.unscaledTime + .1f;
                var meta = new Meta { calibrate = calibrate, reset = reset };
                byte[] jpeg = Array.Empty<byte>();
                // ARFoundation owns the one camera session. Never open a second iPhone camera.
                if (cameraManager != null && ar != null && core.Fusion.IsArTracking
                    && ar.TryGetLatest(out var sample))
                {
                    var world = core.Fusion.SessionToWorld;
                    if (haveWorld && (Vector3.Distance(world.position,lastWorld.position) > .03f
                        || Quaternion.Angle(world.rotation,lastWorld.rotation) > 2f))
                    {
                        meta.reset = true;
                        meta.calibrate = false;
                        reset = true;
                        calibrate = false;
                        havePos = false;
                        lastOptical = -100;
                    }
                    if (!haveWorld || meta.reset) { lastWorld = world; haveWorld = true; }
                    var q = world.rotation * sample.rotation;
                    meta.cameraValid = true;
                    meta.origin = world.position + world.rotation * sample.position;
                    meta.right = q * Vector3.right;
                    meta.up = q * Vector3.up;
                    meta.forward = q * Vector3.forward;
                    if (cameraManager.TryGetIntrinsics(out var k) && cameraManager.TryAcquireLatestCpuImage(out var image))
                    {
                        using (image)
                        {
                            int w = Mathf.Min(640, image.width);
                            int h = Mathf.RoundToInt(image.height * (float)w / image.width);
                            var p = new XRCpuImage.ConversionParams
                            {
                                inputRect = new RectInt(0, 0, image.width, image.height),
                                outputDimensions = new Vector2Int(w, h),
                                outputFormat = TextureFormat.RGB24,
                                transformation = XRCpuImage.Transformation.None
                            };
                            if (frame == null || frame.width != w || frame.height != h)
                            {
                                if (frame != null) Destroy(frame);
                                frame = new Texture2D(w, h, TextureFormat.RGB24, false);
                            }
                            image.Convert(p, new NativeSlice<byte>(frame.GetRawTextureData<byte>()));
                            frame.Apply(false, false);
                            jpeg = frame.EncodeToJPG(65);
                            meta.fx = k.focalLength.x * w / k.resolution.x;
                            meta.fy = k.focalLength.y * h / k.resolution.y;
                            meta.cx = k.principalPoint.x * w / k.resolution.x;
                            meta.cy = k.principalPoint.y * h / k.resolution.y;
                        }
                    }
                }
                float sent = Time.realtimeSinceStartup;
                request = new UnityWebRequest("http://" + host + ":8765/frame", "POST");
                request.uploadHandler = new UploadHandlerRaw(jpeg.Length > 0 ? jpeg : new byte[] { 0 });
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/octet-stream");
                request.SetRequestHeader("X-Tracking-Meta", JsonUtility.ToJson(meta));
                request.timeout = 2;
                yield return request.SendWebRequest();
                rtt = (Time.realtimeSinceStartup - sent) * 1000;
                if (request.result == UnityWebRequest.Result.Success)
                {
                    try
                    {
                        var reply = JsonUtility.FromJson<Reply>(request.downloadHandler.text);
                        if (reply != null)
                        {
                            lastResponse = Time.unscaledTime;
                            reset = false;
                            if (reply.calibrated > calibrated || reply.message == "calibrated") calibrate = false;
                            calibrated = reply.calibrated; balls = reply.balls;
                            detail = reply.message ?? "";
                            source = reply.source ?? "NONE";
                            // Old HTTP results must not teleport the controller.
                            if (rtt < 350 && reply.valid && Finite(reply.pos))
                            {
                                position = havePos ? Vector3.Lerp(position, reply.pos, .6f) : reply.pos;
                                havePos = true; lastOptical = Time.unscaledTime;
                            }
                            if (rtt < 350 && reply.orientation && Finite(reply.forward) && Finite(reply.up)
                                && Vector3.Cross(reply.forward, reply.up).sqrMagnitude > .1f)
                            {
                                var q = Quaternion.LookRotation(reply.forward, reply.up);
                                rotation = haveRotation ? Quaternion.Slerp(rotation, q, .55f) : q;
                                haveRotation = true; lastTag = Time.unscaledTime;
                            }
                        }
                    }
                    catch (Exception e) { detail = "Invalid bridge response: " + e.Message; }
                }
                else detail = "Bridge offline: " + request.error;
                request.Dispose(); request = null;
                yield return null;
            }
        }
        static bool Finite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z)
            && v.sqrMagnitude < 10000;
        static bool FiniteGyro(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z)
            && v.sqrMagnitude < 900f * 900f;
        void ReadImu()
        {
            if (imu == null) return;
            // A bounded drain avoids stalling Unity if the network bursts.
            for (int i = 0; i < 32 && imu.Available > 0; i++)
            {
                try
                {
                    IPEndPoint sender = new IPEndPoint(IPAddress.Any, 0);
                    var data = imu.Receive(ref sender);
                    if (data.Length > 256) continue;
                    var s = JsonUtility.FromJson<Imu>(Encoding.ASCII.GetString(data));
                    if (s == null || !FiniteGyro(new Vector3(s.x, s.y, s.z))
                        || float.IsNaN(s.dt) || s.dt <= 0 || s.dt > .05f) continue;
                    if (haveSeq && unchecked((int)(s.seq - seq)) <= 0 && Time.unscaledTime - lastImu < 1f) continue;
                    seq = s.seq; haveSeq = true; lastImu = Time.unscaledTime;
                    // Rotation is integrated only after a tag has established its initial alignment.
                    if (haveRotation)
                    {
                        var omega = new Vector3(s.x, s.y, s.z);
                        float angle = omega.magnitude * s.dt;
                        if (angle > .0001f) rotation *= Quaternion.AngleAxis(angle, omega.normalized);
                    }
                }
                catch (SocketException) { break; }
                catch (Exception) { }
            }
        }
        void Update()
        {
            if (keyboard != null && keyboard.status != TouchScreenKeyboard.Status.Visible)
            {
                if (keyboard.status == TouchScreenKeyboard.Status.Done) host = keyboard.text.Trim();
                keyboard = null;
            }
            ReadImu();
            if (status == null) return;
            bool fresh = connected && havePos && Time.unscaledTime - lastOptical < Fresh;
            bool gyro = connected && Time.unscaledTime - lastImu < OrientationFresh;
            bool orient = haveRotation && (gyro || Time.unscaledTime - lastTag < OrientationFresh);
            if (wasFresh && !fresh) misses++;
            if (!wasFresh && fresh && misses > 0) recoveries++;
            wasFresh = fresh;
            if (marker != null)
            {
                // Position is never invented during total occlusion. Hide stale tracking.
                marker.SetActive(fresh);
                if (fresh) marker.transform.SetPositionAndRotation(position, orient ? rotation : Quaternion.identity);
                if (markerMat != null) markerMat.color = orient ? new Color(.15f,.85f,1) : new Color(1,.65f,.15f);
            }
            if (round && Time.unscaledTime >= roundEnd)
            {
                round = false; orb.SetActive(false);
                if (score > best) { best = score; PlayerPrefs.SetInt("HybridTrackingBest", best); }
            }
            if (round && fresh && Vector3.Distance(position, orb.transform.position) < .085f)
            {
                score++; PlaceOrb();
            }
            string conn = connected ? (Time.unscaledTime - lastResponse < 2f ? "LINKED" : "CONNECTING") : "OFFLINE";
            status.text = $"{conn}  |  {source}  |  {rtt:F0} ms RTT\n" +
                          $"Position {(fresh ? "LIVE" : "LOST")}  •  Rotation {(orient ? (gyro ? "IMU + tag" : "Tag") : "LOST")}  •  IMU {(gyro ? "LIVE" : "OFF")}\n" +
                          $"Cameras calibrated {calibrated}  |  balls {balls}  |  losses {misses}  |  recoveries {recoveries}\n" +
                          $"XYZ {(fresh ? position.ToString("F2") : "--")}  |  Score {score}  Best {best}  {(round ? Mathf.CeilToInt(roundEnd-Time.unscaledTime)+"s" : "")}\n" +
                          (connected ? detail : $"Laptop {host} • {detail}");
        }
        void StartRound()
        {
            if (!connected || !havePos || Time.unscaledTime-lastOptical >= Fresh) { detail = "Get live tracking first."; return; }
            score = 0; round = true; roundEnd = Time.unscaledTime + 30f;
            orb.SetActive(true); PlaceOrb();
        }
        void PlaceOrb()
        {
            // Reachable virtual targets only. Remain seated/standing still in a clear space.
            var h = core.Head;
            orb.transform.position = h.position + h.forward * .55f + h.right * UnityEngine.Random.Range(-.22f,.22f)
                + Vector3.up * UnityEngine.Random.Range(-.28f,-.10f);
        }
        public override void OnDemoExit(CoreServices services) => StopTracking();
        void OnDestroy()
        {
            StopTracking();
            if (frame != null) Destroy(frame);
            if (markerMat != null) Destroy(markerMat);
            if (orbMat != null) Destroy(orbMat);
        }
        void OnApplicationPause(bool pause) { if (pause) StopTracking(); }
    }
}
