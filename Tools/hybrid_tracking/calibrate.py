"""Generate AprilTag + chessboard and calibrate each external webcam separately."""
import argparse
import json
from pathlib import Path
import cv2
import numpy as np

def printables():
    tag=cv2.aruco.generateImageMarker(cv2.aruco.getPredefinedDictionary(cv2.aruco.DICT_APRILTAG_36h11),0,600)
    cv2.imwrite("apriltag0.png",cv2.copyMakeBorder(tag,75,75,75,75,cv2.BORDER_CONSTANT,value=255))
    board=np.full((900,1200),255,np.uint8)
    for y in range(7):
        for x in range(10):
            if (x+y)%2==0: board[100+y*100:200+y*100,100+x*100:200+x*100]=0
    cv2.imwrite("chessboard.png",board)
    print("Print tag black outer square at 60 mm; chessboard inner squares at a measured known size.")

def calibrate(source,square,output):
    src=int(source) if source.isdecimal() else source
    cap=cv2.VideoCapture(src)
    obj=np.zeros((54,3),np.float32)
    obj[:,:2]=np.mgrid[0:9,0:6].T.reshape(-1,2)*square
    pts=[]; imgs=[]; size=None
    print("Hold a rigid checkerboard at varied distances, angles and image corners. SPACE captures; Q finishes.")
    while True:
        ok,im=cap.read()
        if not ok: break
        gray=cv2.cvtColor(im,cv2.COLOR_BGR2GRAY); size=gray.shape[::-1]
        found,corners=cv2.findChessboardCornersSB(gray,(9,6))
        if found: cv2.drawChessboardCorners(im,(9,6),corners,found)
        cv2.putText(im,f"{len(imgs)} views; SPACE capture, Q finish",(10,30),0,.7,(0,255,0),2)
        cv2.imshow("Calibrate",im); key=cv2.waitKey(10)&255
        if key==32 and found: pts.append(obj.copy()); imgs.append(corners.copy())
        if key==ord("q"): break
    cap.release(); cv2.destroyAllWindows()
    if len(imgs)<15: raise SystemExit("Need at least 15 diverse views.")
    err,K,D,_,_=cv2.calibrateCamera(pts,imgs,size,None,None)
    if err>1: raise SystemExit(f"RMS {err:.2f}px: redo with diverse sharp views.")
    Path(output).write_text(json.dumps(dict(K=K.tolist(),D=D.ravel().tolist(),size=size,rms=err),indent=2))
    print(f"Saved {output}; RMS {err:.3f}px")

if __name__=="__main__":
    p=argparse.ArgumentParser(); p.add_argument("--printables",action="store_true")
    p.add_argument("--source"); p.add_argument("--square-mm",type=float,default=20)
    p.add_argument("--out",default="camera0.json"); a=p.parse_args()
    if a.printables: printables()
    elif a.source is not None: calibrate(a.source,a.square_mm/1000,a.out)
    else: p.error("Choose --printables or --source")
