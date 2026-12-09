using System;
using System.Collections;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Unity.WebRTC;
using UnityEngine;

namespace CardboardXR.Demos
{
    // Receive-only local WebRTC. A short pairing code gates signaling. The media
    // is DTLS-SRTP encrypted, and no Internet server, desktop control or file access
    // is required. Signaling is restricted to a private IPv4 LAN.
    public sealed class SkunkJamMirrorReceiver : MonoBehaviour
    {
        [Serializable] class Sdp {public string type,sdp;}
        RTCPeerConnection peer;
        VideoStreamTrack video;
        AudioStreamTrack audioTrack;
        Texture frame;
        bool connected;
        int generation;
        bool muteRequested;
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void SkunkJamMirrorDiscoverStart();
        [DllImport("__Internal")] static extern void SkunkJamMirrorDiscoverStop();
        [DllImport("__Internal")] static extern int SkunkJamMirrorDiscoverPoll([Out] byte[] buffer,int length);
#endif
        AudioSource audio;
        Coroutine negotiation;
        public string Status {get;private set;}="Disconnected";
        public Texture Frame=>frame;
        public bool Receiving=>frame!=null&&connected&&!Failed;
        public bool Busy=>negotiation!=null;
        public bool Failed {get;private set;}
        public bool HasAudio {get;private set;}
        public bool Muted {get=>muteRequested;set{muteRequested=value;if(audio!=null)audio.mute=value;}}
        public static bool Parse(string text,out IPAddress address,out string code)
        {
            address=null;code=null;
            var parts=(text??"").Trim().Split('/');
            if(parts.Length!=2||parts[1].Length!=6||!IPAddress.TryParse(parts[0],out address)||address.AddressFamily!=AddressFamily.InterNetwork)return false;
            foreach(char c in parts[1])if(c<'0'||c>'9')return false;
            var b=address.GetAddressBytes();
            if(!(b[0]==10||b[0]==192&&b[1]==168||b[0]==172&&b[1]>=16&&b[1]<=31))return false;
            code=parts[1];return true;
        }
        void BeginAudio()
        {
            audio=GetComponent<AudioSource>();if(audio==null)audio=gameObject.AddComponent<AudioSource>();
            audio.playOnAwake=false;audio.loop=true;audio.spatialBlend=0;audio.volume=1;audio.mute=muteRequested;
        }
        public void Discover()
        {
            Disconnect();Failed=false;BeginAudio();Status="Searching for laptop...";
            negotiation=StartCoroutine(DiscoverRoutine());
        }
        IEnumerator DiscoverRoutine()
        {
#if UNITY_IOS && !UNITY_EDITOR
            SkunkJamMirrorDiscoverStart();
            var bytes=new byte[128];float deadline=Time.realtimeSinceStartup+8f;
            yield return null;
            while(Time.realtimeSinceStartup<deadline)
            {
                int n=SkunkJamMirrorDiscoverPoll(bytes,bytes.Length);
                if(n>0&&Parse(Encoding.UTF8.GetString(bytes,0,n),out var ip,out var code))
                {SkunkJamMirrorDiscoverStop();yield return Negotiate(ip,code,generation);yield break;}
                yield return new WaitForSecondsRealtime(.15f);
            }
            SkunkJamMirrorDiscoverStop();
#else
            yield return null;
#endif
            Fail("Laptop not found. Use Manual IP; check Wi-Fi/firewall.");
        }
        void Fail(string message){Status=message;Failed=true;negotiation=null;}
        public void Connect(IPAddress address,string code)
        {
            Disconnect();
            Failed=false;BeginAudio();Status="Connecting to laptop";
            negotiation=StartCoroutine(Negotiate(address,code,generation));
        }
        IEnumerator Negotiate(IPAddress address,string code,int attempt)
        {
            string path="/api/"+code+"/";
            Sdp offer=null;
            float deadline=Time.realtimeSinceStartup+45;
            Status="Approve connection on laptop";
            while(Time.realtimeSinceStartup<deadline)
            {
                var fetch=Task.Run(()=>Request(address,"GET",path+"offer",null));
                while(!fetch.IsCompleted)yield return null;
                if(fetch.IsFaulted){Status="Waiting for laptop: check sender/firewall";}
                else if(!string.IsNullOrEmpty(fetch.Result))
                {
                    try{offer=JsonUtility.FromJson<Sdp>(fetch.Result);}catch(Exception){}
                    if(offer!=null&&offer.type=="offer"&&!string.IsNullOrWhiteSpace(offer.sdp))break;
                }
                yield return new WaitForSecondsRealtime(.6f);
            }
            if(offer==null||offer.type!="offer"||string.IsNullOrWhiteSpace(offer.sdp)){Fail("No approved offer. Restart sharing or approve on laptop.");yield break;}
            Status="Negotiating video and audio";
            peer=new RTCPeerConnection();
            peer.OnTrack=e=>
            {
                if(attempt!=generation)return;
                if(e.Track is VideoStreamTrack vt)
                {
                    video=vt;
                    video.OnVideoReceived+=texture=>{if(attempt!=generation)return;frame=texture;Status=connected?"Video ready":"Receiving texture";};
                }
                else if(e.Track is AudioStreamTrack at)
                {
                    audioTrack=at;audio.SetTrack(at);audio.loop=true;audio.mute=muteRequested;audio.Play();HasAudio=true;
                }
            };
            peer.OnConnectionStateChange=state=>
            {
                if(attempt!=generation)return;
                connected=state==RTCPeerConnectionState.Connected;
                if(state==RTCPeerConnectionState.Failed||state==RTCPeerConnectionState.Closed){Failed=true;Status="Connection lost. Restart sender, then reconnect.";}
                else Status=Receiving?"Video ready":state.ToString();
            };
            var remote=new RTCSessionDescription{type=RTCSdpType.Offer,sdp=offer.sdp};
            var set=peer.SetRemoteDescription(ref remote);yield return set;
            if(set.IsError){Fail("Offer rejected: "+set.Error.message);yield break;}
            var create=peer.CreateAnswer();yield return create;
            if(create.IsError){Fail("Answer failed: "+create.Error.message);yield break;}
            var local=create.Desc;var apply=peer.SetLocalDescription(ref local);yield return apply;
            if(apply.IsError){Fail("Answer rejected: "+apply.Error.message);yield break;}
            float limit=Time.realtimeSinceStartup+15;
            while(peer.GatheringState!=RTCIceGatheringState.Complete&&Time.realtimeSinceStartup<limit)yield return null;
            if(peer.GatheringState!=RTCIceGatheringState.Complete){Fail("LAN ICE timed out. Check network.");yield break;}
            var json=JsonUtility.ToJson(new Sdp{type="answer",sdp=peer.LocalDescription.sdp});
            var post=Task.Run(()=>Request(address,"POST",path+"answer",json));
            while(!post.IsCompleted)yield return null;
            if(post.IsFaulted||string.IsNullOrEmpty(post.Result)){Fail("Laptop answer upload failed. Restart sender.");yield break;}
            limit=Time.realtimeSinceStartup+20;
            while(frame==null&&!Failed&&Time.realtimeSinceStartup<limit)yield return null;
            if(frame==null){Fail("Connected without video. Restart sharing/check Wi-Fi.");yield break;}
            Status=connected?"Video ready":"Video texture received";negotiation=null;
        }
        static string Request(IPAddress address,string method,string path,string body)
        {
            using var client=new TcpClient(AddressFamily.InterNetwork);
            var connect=client.ConnectAsync(address,8765);
            if(!connect.Wait(4500))throw new IOException("Connection timeout");
            client.ReceiveTimeout=5000;client.SendTimeout=5000;
            using var stream=client.GetStream();
            byte[] payload=body==null?Array.Empty<byte>():Encoding.UTF8.GetBytes(body);
            var header=Encoding.ASCII.GetBytes(method+" "+path+" HTTP/1.0\r\nHost: "+address+":8765\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: "+payload.Length+"\r\n\r\n");
            stream.Write(header,0,header.Length);if(payload.Length>0)stream.Write(payload,0,payload.Length);
            using var buffer=new MemoryStream();
            byte[] bytes=new byte[8192];int n;
            while((n=stream.Read(bytes,0,bytes.Length))>0){buffer.Write(bytes,0,n);if(buffer.Length>512000)throw new IOException("Response too large");}
            string response=Encoding.UTF8.GetString(buffer.ToArray());
            int split=response.IndexOf("\r\n\r\n",StringComparison.Ordinal);
            if(split<0)throw new IOException("Invalid signaling response");
            if(response.StartsWith("HTTP/1.0 202 ")||response.StartsWith("HTTP/1.1 202 ")||response.StartsWith("HTTP/1.0 409 ")||response.StartsWith("HTTP/1.1 409 "))return "";
            if(!(response.StartsWith("HTTP/1.0 200 ")||response.StartsWith("HTTP/1.1 200 ")))throw new IOException("Signaling rejected");
            return response.Substring(split+4);
        }
        public void Disconnect()
        {
            generation++;
#if UNITY_IOS && !UNITY_EDITOR
            SkunkJamMirrorDiscoverStop();
#endif
            if(negotiation!=null){StopCoroutine(negotiation);negotiation=null;}
            if(audio!=null)audio.Stop();
            if(peer!=null){peer.Close();peer.Dispose();peer=null;}
            video?.Dispose();audioTrack?.Dispose();video=null;audioTrack=null;frame=null;connected=false;HasAudio=false;Failed=false;Status="Disconnected";
        }
        void OnDestroy()=>Disconnect();
    }
}
