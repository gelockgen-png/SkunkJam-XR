#include <math.h>
#include <stdint.h>
#include <string.h>
#include "apriltag.h"
#include "apriltag_pose.h"
#include "tag36h11.h"

// Five outward-facing upright markers on a rigid neutral 60 mm cube.
// Canonical object axes: X right, Y up, Z front (ID 0).
static apriltag_detector_t *detector;
static apriltag_family_t *family;
typedef struct {double p[3],r[9],weight,error;int id;} candidate;
static const double outward[5][3]={{0,0,1},{-1,0,0},{1,0,0},{0,0,-1},{0,1,0}};
static const double down[5][3]={{0,-1,0},{0,-1,0},{0,-1,0},{0,-1,0},{0,0,1}};
static void cross3(const double *a,const double *b,double *c){
 c[0]=a[1]*b[2]-a[2]*b[1];c[1]=a[2]*b[0]-a[0]*b[2];c[2]=a[0]*b[1]-a[1]*b[0];
}
static double dot3(const double*a,const double*b){return a[0]*b[0]+a[1]*b[1]+a[2]*b[2];}
static void normalize(double*v){double n=sqrt(dot3(v,v));if(n>1e-12)for(int j=0;j<3;j++)v[j]/=n;}
static void center_pose(int id,const double *tagR,const double *tagP,candidate *c){
 // Tag local X right, Y down, Z through the face. Object->tag is transpose
 // of the orthonormal face basis; all detections then share one center.
 double z[3]={-outward[id][0],-outward[id][1],-outward[id][2]},x[3];
 cross3(down[id],z,x);
 double F[9]={x[0],down[id][0],z[0],x[1],down[id][1],z[1],x[2],down[id][2],z[2]};
 for(int i=0;i<3;i++)for(int j=0;j<3;j++){
  c->r[i*3+j]=0;for(int k=0;k<3;k++)c->r[i*3+j]+=tagR[i*3+k]*F[j*3+k];
 }
 for(int i=0;i<3;i++){
  c->p[i]=tagP[i];for(int k=0;k<3;k++)c->p[i]-=c->r[i*3+k]*outward[id][k]*.030;
 }
}
static int agree(const candidate*a,const candidate*b){
 double d=0,trace=0;
 for(int i=0;i<3;i++)d+=pow(a->p[i]-b->p[i],2);
 for(int i=0;i<9;i++)trace+=a->r[i]*b->r[i];
 return d<.035*.035 && trace>1+2*cos(20*3.141592653589793/180);
}
__attribute__((visibility("default")))
int sj_apriltag_detect(const uint8_t *gray,int w,int h,double fx,double fy,
 double cx,double cy,double size,double *out){
 if(!gray||!out||w<=0||h<=0||fx<=0||fy<=0||size<=0)return -1;
 if(!detector){
  family=tag36h11_create();detector=apriltag_detector_create();
  if(!family||!detector)return -1;
  detector->nthreads=2;detector->quad_decimate=1.0;detector->refine_edges=1;
  apriltag_detector_add_family_bits(detector,family,1);
 }
 image_u8_t image={.width=w,.height=h,.stride=w,.buf=(uint8_t*)gray};
 zarray_t*detections=apriltag_detector_detect(detector,&image);
 if(!detections)return -1;
 candidate all[5]={0};int count=0;
 for(int i=0;i<zarray_size(detections);i++){
  apriltag_detection_t*d=NULL;zarray_get(detections,i,&d);
  if(d->id<0||d->id>4||d->decision_margin<25||d->hamming>1)continue;
  apriltag_detection_info_t info={.det=d,.tagsize=size,.fx=fx,.fy=fy,.cx=cx,.cy=cy};
  apriltag_pose_t pose={0};double error=estimate_tag_pose(&info,&pose);
  if(pose.R&&pose.t&&isfinite(error)&&error<.001){
   double p[3],r[9];int valid=1;
   for(int j=0;j<3;j++){p[j]=MATD_EL(pose.t,j,0);valid&=isfinite(p[j]);}
   for(int j=0;j<9;j++){r[j]=MATD_EL(pose.R,j/3,j%3);valid&=isfinite(r[j]);}
   if(valid&&p[2]>.08&&p[2]<2.5){
    candidate c={0};center_pose(d->id,r,p,&c);c.id=d->id;c.error=error;
    double n=sqrt(dot3(p,p));double facing=(r[2]*p[0]+r[5]*p[1]+r[8]*p[2])/n;
    c.weight=d->decision_margin*fmax(.05,facing);
    if(facing>.08){
     int idx=-1;for(int j=0;j<count;j++)if(all[j].id==c.id)idx=j;
     if(idx>=0){if(c.weight>all[idx].weight)all[idx]=c;}
     else if(count<5)all[count++]=c;
    }
   }
  }
  if(pose.R)matd_destroy(pose.R);if(pose.t)matd_destroy(pose.t);
 }
 apriltag_detections_destroy(detections);
 if(!count)return 0;
 // Prefer the mutually consistent group, then its weighted pose.
 int best=0;double bestScore=-1;
 for(int i=0;i<count;i++){
  double score=0;for(int j=0;j<count;j++)if(agree(&all[i],&all[j]))score+=all[j].weight;
  if(score>bestScore){bestScore=score;best=i;}
 }
 double total=0,p[3]={0},x[3]={0},y[3]={0},err=0;
 for(int i=0;i<count;i++)if(agree(&all[best],&all[i])){
  double wt=all[i].weight;total+=wt;err+=wt*all[i].error;
  for(int j=0;j<3;j++){p[j]+=wt*all[i].p[j];x[j]+=wt*all[i].r[j*3];y[j]+=wt*all[i].r[j*3+1];}
 }
 if(total<=0)return 0;
 normalize(x);double xy=dot3(x,y);for(int j=0;j<3;j++)y[j]-=xy*x[j];normalize(y);
 double z[3];cross3(x,y,z);normalize(z);
 for(int j=0;j<3;j++){out[j]=p[j]/total;out[3+j*3]=x[j];out[4+j*3]=y[j];out[5+j*3]=z[j];}
 out[12]=err/total;return out[2]>.08?1:0;
}
