#include "ArenaMotion.h"
#include <assert.h>
#include <stdio.h>
int main(void){
 SJWall w[64];int n=sj_layout(w);assert(n==38);
 SJPoint p={-10.5f,7};assert(!sj_blocked(p,.28f,w,n));
 p=sj_move(p,-20,0,.28f,w,n);assert(p.x>-14&&p.x<-13);
 p=(SJPoint){-8,5};p=sj_move(p,3,0,.28f,w,n);assert(p.x<-7);
 p=(SJPoint){-8,7};p=sj_move(p,3,0,.28f,w,n);assert(p.x>-7);
 p=(SJPoint){-8,5};p=sj_move(p,3,1,.28f,w,n);assert(p.z>5.9f);
 // Reachability: all room centers connected through centered doors.
 p=(SJPoint){-10.5f,7};
 for(int i=0;i<3;i++){p=sj_move(p,7,0,.28f,w,n);assert(fabsf(p.x-(-3.5f+7*i))<.05f);}
 for(int j=0;j<2;j++){p=sj_move(p,0,-7,.28f,w,n);assert(fabsf(p.z-(0-7*j))<.05f);}
 puts("Arena motion: collision, sliding, doorways and room connectivity passed.");
 return 0;
}