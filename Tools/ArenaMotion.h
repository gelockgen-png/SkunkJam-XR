#pragma once
#include <math.h>
typedef struct {float x,z,w,d;} SJWall;
typedef struct {float x,z;} SJPoint;
static inline float sj_clamp(float x,float a,float b){return fminf(b,fmaxf(a,x));}
static inline int sj_blocked(SJPoint p,float r,const SJWall *walls,int n){
 for(int i=0;i<n;i++){
  const SJWall *w=walls+i;
  float dx=p.x-sj_clamp(p.x,w->x-w->w*.5f,w->x+w->w*.5f);
  float dz=p.z-sj_clamp(p.z,w->z-w->d*.5f,w->z+w->d*.5f);
  if(dx*dx+dz*dz<r*r)return 1;
 }return 0;
}
static inline SJPoint sj_move(SJPoint p,float dx,float dz,float r,const SJWall *walls,int n){
 int steps=(int)ceilf(hypotf(dx,dz)/.035f);if(steps<1)steps=1;
 dx/=steps;dz/=steps;
 for(int i=0;i<steps;i++){
  SJPoint q={p.x+dx,p.z};if(!sj_blocked(q,r,walls,n))p=q;
  q=(SJPoint){p.x,p.z+dz};if(!sj_blocked(q,r,walls,n))p=q;
 }return p;
}
static inline int sj_layout(SJWall *w){
 int n=0;const float t=.18f;
 w[n++]=(SJWall){0,-10.5f,28,t};w[n++]=(SJWall){0,10.5f,28,t};
 w[n++]=(SJWall){-14,0,t,21};w[n++]=(SJWall){14,0,t,21};
 // Twelve rooms with a doorway in every shared partition.
 for(int i=1;i<4;i++)for(int j=0;j<3;j++){
  float x=-14+7*i,z=-10.5f+7*j;
  w[n++]=(SJWall){x,z+1.325f,t,2.65f};
  w[n++]=(SJWall){x,z+5.675f,t,2.65f};
 }
 for(int j=1;j<3;j++)for(int i=0;i<4;i++){
  float x=-14+7*i,z=-10.5f+7*j;
  w[n++]=(SJWall){x+1.325f,z,2.65f,t};
  w[n++]=(SJWall){x+5.675f,z,2.65f,t};
 }
 return n;
}
