// Wrapper around AprilRobotics AprilTag 3 (BSD). iOS arm64 static library.
#include <math.h>
#include <stdint.h>
#include "apriltag.h"
#include "apriltag_pose.h"
#include "tag36h11.h"
#include "common/image_u8.h"
#include "common/matd.h"
static apriltag_detector_t *detector;
static apriltag_family_t *family;
void SJTagRelease(void) {
    if(detector) apriltag_detector_destroy(detector);
    if(family) tag36h11_destroy(family);
    detector=0;family=0;
}
int SJTagDetect(const uint8_t *rgba,int w,int h,float fx,float fy,float cx,float cy,float size,float *out,int cap) {
    if(!rgba||!out||w<=0||h<=0||w>4096||h>4096||fx<=0||fy<=0||size<=0||cap<=0)return 0;
    if(!detector){
        detector=apriltag_detector_create();family=tag36h11_create();
        apriltag_detector_add_family_bits(detector,family,1);
        detector->nthreads=2;detector->quad_decimate=1.5;detector->refine_edges=1;
    }
    image_u8_t *gray=image_u8_create(w,h);
    if(!gray)return 0;
    for(int y=0;y<h;y++)for(int x=0;x<w;x++){
        const uint8_t *p=rgba+4*(y*w+x);
        gray->buf[y*gray->stride+x]=(uint8_t)((77*p[0]+150*p[1]+29*p[2])>>8);
    }
    zarray_t *detections=apriltag_detector_detect(detector,gray);
    int count=0;
    for(int i=0;i<zarray_size(detections)&&count<cap;i++){
        apriltag_detection_t *d;zarray_get(detections,i,&d);
        if(d->id<0||d->id>4||d->hamming>1||d->decision_margin<25)continue;
        apriltag_detection_info_t info={.det=d,.tagsize=size,.fx=fx,.fy=fy,.cx=cx,.cy=cy};
        apriltag_pose_t pose={0};
        double err=estimate_tag_pose(&info,&pose);
        if(pose.R&&pose.t&&isfinite(err)&&err<0.001&&MATD_EL(pose.t,2,0)>0){
            float *o=out+14*count;
            o[0]=d->id;o[1]=d->decision_margin;
            for(int k=0;k<3;k++){o[2+k]=MATD_EL(pose.t,k,0);o[5+k]=MATD_EL(pose.R,k,2);o[8+k]=MATD_EL(pose.R,k,1);}
            double z=MATD_EL(pose.t,2,0);
            double norm=sqrt(pow(MATD_EL(pose.t,0,0),2)+pow(MATD_EL(pose.t,1,0),2)+z*z);
            double facing=(MATD_EL(pose.R,0,2)*MATD_EL(pose.t,0,0)+MATD_EL(pose.R,1,2)*MATD_EL(pose.t,1,0)+MATD_EL(pose.R,2,2)*z)/norm;
            o[11]=fmax(0.05,facing);o[12]=(float)err;o[13]=d->hamming;
            count++;
        }
        if(pose.R)matd_destroy(pose.R);
        if(pose.t)matd_destroy(pose.t);
    }
    apriltag_detections_destroy(detections);image_u8_destroy(gray);
    return count;
}
