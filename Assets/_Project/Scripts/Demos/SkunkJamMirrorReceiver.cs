using System;
using System.Collections;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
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
        MediaStream receiveStream;
        AudioSource audio;
        Coroutine negotiation;
        public string Status {get;private set;}="Disconnected";
        public Texture Frame=>video?.Texture;
        public bool HasAudio {get;private set;}
        public bool Muted {get=>audio==null||audio.mute;set{if(audio!=null)audio.mute=value;}}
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
        public void Connect(IPAddress address,string code)
        {
            Disconnect();
            audio=GetComponent<AudioSource>();if(audio==null)audio=gameObject.AddComponent<AudioSource>();
            audio.playOnAwake=false;audio.loop=true;audio.spatialBlend=0;audio.volume=1;
            Status="Connecting to laptop";
            negotiation=StartCoroutine(Negotiate(address,code));
        }
        IEnumerator Negotiate(IPAddress address,string code)
        {
            string path="/api/"+code+"/";
            var fetch=Task.Run(()=>Request(address,"GET",path+"offer",null));
            while(!fetch.IsCompleted)yield return null;
            if(fetch.IsFaulted){Status="No laptop offer: check Wi-Fi, sharing and code";yield break;}
            Sdp offer=null;try{offer=JsonUtility.FromJson<Sdp>(fetch.Result);}catch(Exception){}
            if(offer==null||offer.type!="offer"||string.IsNullOrWhiteSpace(offer.sdp)){Status="Invalid laptop offer";yield break;}
            peer=new RTCPeerConnection();
            receiveStream=new MediaStream();
            receiveStream.OnAddTrack=e=>
            {
                if(e.Track is VideoStreamTrack vt){video=vt;Status="Receiving video";}
                else if(e.Track is AudioStreamTrack at)
                {audio.SetTrack(at);audio.loop=true;audio.Play();HasAudio=true;}
            };
            peer.OnTrack=e=>receiveStream.AddTrack(e.Track);
            peer.OnConnectionStateChange=state=>Status=state.ToString();
            var remote=new RTCSessionDescription{type=RTCSdpType.Offer,sdp=offer.sdp};
            var set=peer.SetRemoteDescription(ref remote);yield return set;
            if(set.IsError){Status="Offer rejected: "+set.Error.message;yield break;}
            var create=peer.CreateAnswer();yield return create;
            if(create.IsError){Status="Answer creation failed: "+create.Error.message;yield break;}
            var local=create.Desc;var apply=peer.SetLocalDescription(ref local);yield return apply;
            if(apply.IsError){Status="Answer rejected: "+apply.Error.message;yield break;}
            float limit=Time.realtimeSinceStartup+12;
            while(peer.GatheringState!=RTCIceGatheringState.Complete&&Time.realtimeSinceStartup<limit)yield return null;
            if(peer.GatheringState!=RTCIceGatheringState.Complete){Status="LAN ICE gathering timed out";yield break;}
            var json=JsonUtility.ToJson(new Sdp{type="answer",sdp=peer.LocalDescription.sdp});
            var post=Task.Run(()=>Request(address,"POST",path+"answer",json));
            while(!post.IsCompleted)yield return null;
            if(post.IsFaulted){Status="Laptop answer upload failed";yield break;}
            Status="Negotiated; waiting for video";
            negotiation=null;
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
            if(split<0||!(response.StartsWith("HTTP/1.0 200 ")||response.StartsWith("HTTP/1.1 200 ")))throw new IOException("Signaling rejected");
            return response.Substring(split+4);
        }
        public void Disconnect()
        {
            if(negotiation!=null){StopCoroutine(negotiation);negotiation=null;}
            if(audio!=null)audio.Stop();
            if(peer!=null){peer.Close();peer.Dispose();peer=null;}
            receiveStream?.Dispose();receiveStream=null;
            video=null;HasAudio=false;Status="Disconnected";
        }
        void OnDestroy()=>Disconnect();
    }
}
