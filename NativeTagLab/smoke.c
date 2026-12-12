#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "apriltag.h"
#include "tag36h11.h"
extern int sj_apriltag_detect(const uint8_t*,int,int,double,double,double,double,double,double*);
int main(void){
    enum {W=640,H=480,S=12};
    uint8_t *buf=malloc(W*H);
    memset(buf,255,W*H);
    apriltag_family_t *fam=tag36h11_create();
    image_u8_t *tag=apriltag_to_image(fam,0);
    int left=(W-tag->width*S)/2,top=(H-tag->height*S)/2;
    for(int y=0;y<tag->height*S;y++)for(int x=0;x<tag->width*S;x++)
        buf[(top+y)*W+left+x]=tag->buf[(y/S)*tag->stride+x/S];
    double p[13]={0};
    int hit=sj_apriltag_detect(buf,W,H,600,600,319.5,239.5,.048,p);
    printf("Official ID 0: result=%d z=%f m, expected 0.300 m\n",hit,p[2]);
    if(hit!=1||fabs(p[2]-.300)>.03)return 1;
    memset(buf,255,W*H);
    if(sj_apriltag_detect(buf,W,H,600,600,319.5,239.5,.048,p)!=0)return 2;
    printf("Blank image correctly rejected.\n");
    free(buf);image_u8_destroy(tag);tag36h11_destroy(fam);
    return 0;
}
