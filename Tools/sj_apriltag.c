#include <math.h>
#include <stdint.h>
#include <string.h>
#include "apriltag.h"
#include "apriltag_pose.h"
#include "tag36h11.h"

// Single worker, single detector, retained for the app lifetime.
static apriltag_detector_t *detector;
static apriltag_family_t *family;

__attribute__((visibility("default")))
int sj_apriltag_detect(const uint8_t *gray,int w,int h,double fx,double fy,
                       double cx,double cy,double size,double *out)
{
    if(!gray || !out || w<=0 || h<=0 || fx<=0 || fy<=0 || size<=0) return -1;
    if(!detector) {
        family=tag36h11_create();
        detector=apriltag_detector_create();
        if(!family || !detector) return -1;
        detector->nthreads=2;
        detector->quad_decimate=1.0;
        detector->refine_edges=1;
        apriltag_detector_add_family_bits(detector,family,1);
    }
    image_u8_t image={.width=w,.height=h,.stride=w,.buf=(uint8_t *)gray};
    zarray_t *detections=apriltag_detector_detect(detector,&image);
    if(!detections) return -1;
    apriltag_detection_t *best=NULL;
    for(int i=0;i<zarray_size(detections);i++){
        apriltag_detection_t *d=NULL;
        zarray_get(detections,i,&d);
        if(d->id==0 && d->decision_margin>=20 &&
           (!best || d->decision_margin>best->decision_margin)) best=d;
    }
    int result=0;
    if(best) {
        apriltag_detection_info_t info={.det=best,.tagsize=size,.fx=fx,.fy=fy,.cx=cx,.cy=cy};
        apriltag_pose_t pose={0};
        double error=estimate_tag_pose(&info,&pose);
        if(pose.R && pose.t && isfinite(error)){
            for(int i=0;i<3;i++)out[i]=MATD_EL(pose.t,i,0);
            for(int i=0;i<3;i++)for(int j=0;j<3;j++)out[3+i*3+j]=MATD_EL(pose.R,i,j);
            out[12]=error;
            result=out[2]>0?1:0;
            for(int i=0;i<13;i++)if(!isfinite(out[i]))result=0;
        }
        if(pose.R)matd_destroy(pose.R);
        if(pose.t)matd_destroy(pose.t);
    }
    apriltag_detections_destroy(detections);
    return result;
}
