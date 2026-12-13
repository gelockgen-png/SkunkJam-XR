"""SkunkJam private-LAN tracking bridge; OpenCV optical coordinates -> Unity world.
Use only with consenting participants on a trusted isolated LAN. No images stored.
"""
import argparse
import json
import math
import threading
import time
from pathlib import Path

import cv2
import numpy as np
from flask import Flask, request, jsonify

app = Flask(__name__)
app.config["MAX_CONTENT_LENGTH"] = 2 * 1024 * 1024
LOCK = threading.Lock()
DICTIONARY = cv2.aruco.getPredefinedDictionary(cv2.aruco.DICT_APRILTAG_36h11)
TAG = 0
CAMS = []
CFG = {"tag_m": .06, "ball_m": .04, "ball_offset_m": [0, -.065, 0],
       "flip_main": True, "main_roll_deg": 0}
DIST0 = np.zeros(5)
MAX_AGE = .18

def arr(v):
    return np.array([v["x"], v["y"], v["z"]], dtype=float)

def vec(v):
    return dict(zip(("x","y","z"), map(float, v)))

def mat(R, t):
    m = np.eye(4); m[:3,:3] = R; m[:3,3] = np.asarray(t).reshape(3)
    return m

def transform(m, p):
    return m[:3,:3] @ p + m[:3,3]

def camera_world(meta):
    if not meta.get("cameraValid"):
        return None
    a = math.radians(float(CFG["main_roll_deg"]))
    r, u, f = [arr(meta[n]) for n in ("right","up","forward")]
    # Raw sensor axes can differ from device orientation: configurable roll.
    x = math.cos(a)*r + math.sin(a)*u
    y = -math.sin(a)*r + math.cos(a)*u
    return mat(np.column_stack((x, -y, f)), arr(meta["origin"]))

def tag_pose(frame, K, D):
    gray = cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)
    detector = cv2.aruco.ArucoDetector(DICTIONARY, cv2.aruco.DetectorParameters())
    corners, ids, _ = detector.detectMarkers(gray)
    if ids is None: return None
    s = float(CFG["tag_m"])/2
    # Tag frame: x right, y down, z through the printed surface.
    obj = np.array([[-s,-s,0],[s,-s,0],[s,s,0],[-s,s,0]], np.float64)
    for c, i in zip(corners, ids.ravel()):
        if int(i) != TAG: continue
        p = c.reshape(4,2).astype(np.float64)
        ok, rv, tv = cv2.solvePnP(obj,p,K,D,flags=cv2.SOLVEPNP_ITERATIVE)
        if not ok or tv[2,0] <= .08 or tv[2,0] > 5: continue
        proj = cv2.projectPoints(obj,rv,tv,K,D)[0].reshape(4,2)
        error = np.sqrt(np.mean(np.sum((proj-p)**2,axis=1)))
        if error > 2.5 or cv2.contourArea(p.astype(np.float32)) < 100: continue
        return mat(cv2.Rodrigues(rv)[0],tv)
    return None

def ball_pixel(frame):
    hsv = cv2.cvtColor(frame,cv2.COLOR_BGR2HSV)
    mask = cv2.inRange(hsv,np.array([35,85,110]),np.array([95,255,255]))
    mask = cv2.morphologyEx(mask,cv2.MORPH_CLOSE,np.ones((5,5),np.uint8))
    contours,_ = cv2.findContours(mask,cv2.RETR_EXTERNAL,cv2.CHAIN_APPROX_SIMPLE)
    candidates = []
    for c in contours:
        area = cv2.contourArea(c)
        if area < 25: continue
        perimeter = cv2.arcLength(c,True)
        if perimeter <= 0 or 4*np.pi*area/(perimeter**2) < .55: continue
        (x,y),r = cv2.minEnclosingCircle(c)
        if r < 3 or area/(math.pi*r*r) < .48: continue
        if x-r < 1 or y-r < 1 or x+r >= frame.shape[1]-1 or y+r >= frame.shape[0]-1: continue
        candidates.append((area,(x,y,r)))
    candidates.sort(reverse=True)
    if not candidates or (len(candidates)>1 and candidates[1][0]>.6*candidates[0][0]):
        return None
    return candidates[0][1]

def ray_for(pixel,K,D,world):
    x,y,_ = pixel
    norm = cv2.undistortPoints(np.array([[[x,y]]],dtype=float),K,D).reshape(2)
    d = world[:3,:3] @ np.array([*norm,1.])
    return world[:3,3], d/np.linalg.norm(d)

def triangulate(rays):
    if len(rays)<2: return None
    if max(np.linalg.norm(a[0]-b[0]) for a in rays for b in rays)<.06: return None
    if max(np.linalg.norm(np.cross(a[1],b[1])) for a in rays for b in rays)<.07: return None
    A=np.zeros((3,3)); B=np.zeros(3)
    for origin,d in rays:
        M=np.eye(3)-np.outer(d,d); A+=M; B+=M@origin
    if np.linalg.cond(A)>1000: return None
    point=np.linalg.solve(A,B)
    for origin,d in rays:
        delta=point-origin
        if not .08 < np.dot(delta,d) < 5 or np.linalg.norm(np.cross(delta,d))>.035:
            return None
    return point

def mono_ball(pixel,K,D,world):
    x,y,r=pixel
    pts=cv2.undistortPoints(np.array([[[x,y]],[[x+r,y]],[[x-r,y]]],dtype=float),K,D).reshape(3,2)
    angular_radius=np.linalg.norm(pts[1]-pts[2])/2
    if angular_radius <= 0: return None
    z=CFG["ball_m"]/(2*angular_radius)
    if not .12 < z < 3: return None
    return transform(world,np.array([pts[0,0]*z,pts[0,1]*z,z]))

class Camera:
    def __init__(self, spec):
        self.source = spec["source"]
        self.mount = spec.get("mount","room")
        if self.mount not in ("room","head"): raise ValueError("mount must be room or head")
        calib=json.loads(Path(spec["calibration"]).read_text())
        self.K=np.asarray(calib["K"],dtype=float); self.D=np.asarray(calib["D"],dtype=float)
        self.res=tuple(calib["size"])
        self.latest=None; self.extrinsic=None
        threading.Thread(target=self.run,daemon=True).start()
    def run(self):
        while True:
            cap=cv2.VideoCapture(self.source)
            cap.set(cv2.CAP_PROP_FRAME_WIDTH,self.res[0]); cap.set(cv2.CAP_PROP_FRAME_HEIGHT,self.res[1])
            cap.set(cv2.CAP_PROP_BUFFERSIZE,1)
            if not cap.isOpened():
                print("Camera unavailable:",self.source,flush=True); cap.release(); time.sleep(2); continue
            while True:
                ok,frame=cap.read()
                if not ok: break
                stamp=time.monotonic()
                if (frame.shape[1],frame.shape[0]) != self.res:
                    print("Camera size mismatch:",self.source,frame.shape,self.res,flush=True); break
                p=ball_pixel(frame); tag=tag_pose(frame,self.K,self.D)
                with LOCK: self.latest=(stamp,p,tag)
            cap.release()
            with LOCK: self.latest=None
            time.sleep(1)

@app.get("/health")
def health():
    return jsonify(ok=True, cameras=len(CAMS))

@app.post("/frame")
def frame_request():
    with LOCK:
        return process_frame()

def process_frame():
    now=time.monotonic()
    meta=json.loads(request.headers.get("X-Tracking-Meta","{}"))
    if meta.get("reset"):
        for c in CAMS: c.extrinsic=None
    main_world=camera_world(meta)
    tag=None
    raw=request.get_data()
    if main_world is not None and len(raw)>8 and min(meta["fx"],meta["fy"])>0:
        image=cv2.imdecode(np.frombuffer(raw,np.uint8),cv2.IMREAD_COLOR)
        if image is not None:
            if CFG["flip_main"]: image=cv2.flip(image,0)
            K=np.array([[meta["fx"],0,meta["cx"]],[0,meta["fy"],meta["cy"]],[0,0,1.]])
            tag=tag_pose(image,K,DIST0)
    message="Hold marker still in shared view to calibrate." if meta.get("calibrate") else "Tracking lab"
    tag_world=main_world@tag if tag is not None else None
    rays=[]; mono=[]; visible=0; stamps=[]
    for c in CAMS:
        if c.latest is None: continue
        stamp,p,ctag=c.latest
        if now-stamp>MAX_AGE: continue
        if meta.get("calibrate") and tag is not None and ctag is not None:
            # Held-still shared tag observation. Room cameras are world-fixed;
            # headset cameras store their relative pose to the main camera.
            c.extrinsic=(tag_world if c.mount=="room" else tag)@np.linalg.inv(ctag)
            message="calibrated"
        if c.extrinsic is None or p is None: continue
        world=c.extrinsic if c.mount=="room" else (main_world@c.extrinsic if main_world is not None else None)
        if world is None: continue
        visible+=1; stamps.append(stamp); rays.append(ray_for(p,c.K,c.D,world))
        point=mono_ball(p,c.K,c.D,world)
        if point is not None: mono.append(point)
    point=None; source="NONE"
    if tag_world is not None:
        point=transform(tag_world,np.asarray(CFG["ball_offset_m"]))
        source="APRILTAG"
        # Compare independent estimate for diagnostics; never blend a grossly wrong green reflection.
        if len(rays)>=2 and max(stamps)-min(stamps)<.06:
            stereo=triangulate(rays)
            if stereo is not None and np.linalg.norm(stereo-point)<.07:
                point=.75*point+.25*stereo; source="TAG + STEREO"
    elif len(rays)>=2 and max(stamps)-min(stamps)<.06:
        point=triangulate(rays)
        if point is not None: source="LED STEREO"
    if point is None and mono:
        # Single-ball range is explicitly approximate; do not average conflicting cameras.
        point=mono[0]; source="LED MONO (APPROX)"
    return jsonify(valid=point is not None,orientation=tag_world is not None,tag=tag_world is not None,
                   pos=vec(point if point is not None else np.zeros(3)),
                   forward=vec(tag_world[:3,2] if tag_world is not None else [0,0,1]),
                   up=vec(-tag_world[:3,1] if tag_world is not None else [0,1,0]),
                   calibrated=sum(c.extrinsic is not None for c in CAMS),balls=visible,
                   source=source,message=message)

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("--config",default="config.json")
    parser.add_argument("--bind",required=True,help="Your laptop private IPv4, not 0.0.0.0")
    args=parser.parse_args()
    import ipaddress
    ip=ipaddress.ip_address(args.bind)
    if ip.version!=4 or not any(ip in ipaddress.ip_network(n) for n in ("10.0.0.0/8","172.16.0.0/12","192.168.0.0/16")):
        parser.error("Bind to a private LAN IPv4 address.")
    cfg=json.loads(Path(args.config).read_text())
    CFG.update({k:v for k,v in cfg.items() if k!="cameras"})
    CAMS.extend(Camera(c) for c in cfg.get("cameras",[]))
    print("SkunkJam bridge:",args.bind,8765,flush=True)
    app.run(host=args.bind,port=8765,threaded=True,debug=False)

if __name__=="__main__": main()
