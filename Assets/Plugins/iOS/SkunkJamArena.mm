#import <UIKit/UIKit.h>
#import <SceneKit/SceneKit.h>
#import <ARKit/ARKit.h>
#import <CoreBluetooth/CoreBluetooth.h>
#import <QuartzCore/QuartzCore.h>
#import <simd/simd.h>
#include <stdint.h>
#include <math.h>
#include <zlib.h>
#include <vector>
#include "ArenaMotion.h"
extern "C" ARFrame *SJGetArenaFrame(void);
extern "C" int sj_apriltag_detect(const uint8_t *,int,int,double,double,double,double,double *);
static NSString *const ArenaService=@"6b8a1001-6c7e-4c19-a830-5a6a6a1b0001";
static NSString *const ArenaCharacteristic=@"6b8a1002-6c7e-4c19-a830-5a6a6a1b0001";
static uint16_t U16(const uint8_t *p){return p[0]|((uint16_t)p[1]<<8);}
static simd_float3 V(float x,float y,float z){return simd_make_float3(x,y,z);}
static simd_float3 vec(SCNVector3 p){return V(p.x,p.y,p.z);}
static simd_quatf Q(simd_float4x4 m){
 matrix_float3x3 a={m.columns[0].xyz,m.columns[1].xyz,m.columns[2].xyz};return simd_quaternion(a);
}
static UIColor *rgb(int c){return [UIColor colorWithRed:((c>>16)&255)/255.0 green:((c>>8)&255)/255.0 blue:(c&255)/255.0 alpha:1];}
static SCNMaterial *mat(int c,float metal=0,float rough=.8f){
 SCNMaterial *m=[SCNMaterial material];m.diffuse.contents=rgb(c);m.lightingModelName=SCNLightingModelPhysicallyBased;m.metalness.contents=@(metal);m.roughness.contents=@(rough);return m;
}
static SCNNode *box(SCNNode *parent,float x,float y,float z,float w,float h,float d,SCNMaterial *m,float bevel=0){
 SCNBox *g=[SCNBox boxWithWidth:w height:h length:d chamferRadius:bevel];g.firstMaterial=m;
 SCNNode *n=[SCNNode nodeWithGeometry:g];n.position=SCNVector3Make(x,y,z);[parent addChildNode:n];return n;
}
static SCNNode *profile(SCNNode *parent,const float *p,int count,float depth,SCNMaterial *m,float chamfer=.005f){
 UIBezierPath *path=[UIBezierPath bezierPath];[path moveToPoint:CGPointMake(p[0],p[1])];
 for(int i=1;i<count;i++)[path addLineToPoint:CGPointMake(p[i*2],p[i*2+1])];[path closePath];
 SCNShape *g=[SCNShape shapeWithPath:path extrusionDepth:depth];g.chamferRadius=chamfer;g.firstMaterial=m;
 SCNNode *n=[SCNNode nodeWithGeometry:g];n.eulerAngles=SCNVector3Make(0,M_PI_2,0);[parent addChildNode:n];return n;
}
static SCNNode *capsule(SCNNode *p,float r,float h,SCNMaterial *m){
 SCNCapsule *g=[SCNCapsule capsuleWithCapRadius:r height:h];g.radialSegmentCount=10;g.capSegmentCount=4;g.firstMaterial=m;
 SCNNode *n=[SCNNode nodeWithGeometry:g];[p addChildNode:n];return n;
}
static void segment(SCNNode *n,simd_float3 a,simd_float3 b,float h){
 simd_float3 d=b-a;float l=simd_length(d);n.simdPosition=(a+b)*.5f;
 if(l>.0001f){n.simdOrientation=simd_quaternion(V(0,1,0),d/l);n.simdScale=V(1,l/h,1);}
}
static UIImage *woodTexture(void){
 UIGraphicsImageRendererFormat *fmt=[UIGraphicsImageRendererFormat defaultFormat];fmt.scale=1;fmt.opaque=YES;
 UIGraphicsImageRenderer *r=[[UIGraphicsImageRenderer alloc]initWithSize:CGSizeMake(256,256) format:fmt];
 return [r imageWithActions:^(UIGraphicsImageRendererContext *ctx){
  CGContextRef c=ctx.CGContext;CGContextSetFillColorWithColor(c,rgb(0x9d8059).CGColor);CGContextFillRect(c,CGRectMake(0,0,256,256));
  uint32_t s=12789;for(int i=0;i<1300;i++){s=s*1664525+1013904223;float x=(s&255);s=s*1664525+1013904223;float y=(s&255);s=s*1664525+1013904223;float l=2+(s&15);float a=(s>>8&255)*M_PI/128;
   CGContextSetStrokeColorWithColor(c,[UIColor colorWithWhite:(s&256)?.25:.94 alpha:.13].CGColor);CGContextSetLineWidth(c,.6+(s&3)*.18);CGContextMoveToPoint(c,x,y);CGContextAddLineToPoint(c,x+cosf(a)*l,y+sinf(a)*l);CGContextStrokePath(c);}
 }];
}
// Rook is a display-only reduced mesh derived from Character Kit V2.
// Original character asset remains unchanged.
static SCNGeometry *rookGeometry(int part){
 NSString *path=[NSBundle.mainBundle pathForResource:@"RookLOD" ofType:@"b64"];if(!path)return nil;
 NSString *encoded=[NSString stringWithContentsOfFile:path encoding:NSUTF8StringEncoding error:nil];if(!encoded)return nil;
 NSData *data=[[NSData alloc]initWithBase64EncodedString:encoded options:NSDataBase64DecodingIgnoreUnknownCharacters];if(!data)return nil;
 std::vector<uint8_t> raw(12014);uLongf sz=raw.size();
 if(uncompress(raw.data(),&sz,(const Bytef*)data.bytes,data.length)!=Z_OK||sz!=raw.size())return nil;
 const uint8_t *d=raw.data();int n=U16(d),f=U16(d+2);float step=U16(d+4)*.001f;
 if(n!=590||f!=1608||6+4*n+6*f!=(int)sz)return nil;
 std::vector<SCNVector3> p(n),norm(n);std::vector<float> colors(n*4);
 for(int i=0;i<n;i++){p[i]=SCNVector3Make((int8_t)d[6+i]*step,(int8_t)d[6+n+i]*step,(int8_t)d[6+2*n+i]*step);
  uint8_t c=d[6+3*n+i];colors[i*4]=(c>>5)/7.f;colors[i*4+1]=((c>>2)&7)/7.f;colors[i*4+2]=(c&3)/3.f;colors[i*4+3]=1;}
 std::vector<uint16_t> all,ind;const uint8_t *face=d+6+4*n;int a=0;
 for(int i=0;i<f;i++){a+=U16(face+i*2);int b=a+U16(face+2*f+i*2),c=a+U16(face+4*f+i*2);
  if(a>=n||b>=n||c>=n)return nil;
  simd_float3 cross=simd_cross(vec(p[b])-vec(p[a]),vec(p[c])-vec(p[a]));
  for(int k:{a,b,c}){norm[k].x+=cross.x;norm[k].y+=cross.y;norm[k].z+=cross.z;}
  float y=(p[a].y+p[b].y+p[c].y)/3,x=(p[a].x+p[b].x+p[c].x)/3;
  bool keep=part==0||(part==1&&y>=.89f&&y<1.49f&&fabsf(x)<.225f)||(part==2&&y<.89f&&x>=0)||(part==3&&y<.89f&&x<0);
  if(keep){ind.push_back(a);ind.push_back(b);ind.push_back(c);}
 }
 if(ind.empty())return nil;
 for(int i=0;i<n;i++){simd_float3 q=vec(norm[i]);float l=simd_length(q);q=l>.00001?q/l:V(0,1,0);norm[i]=SCNVector3Make(q.x,q.y,q.z);}
 SCNGeometrySource *ps=[SCNGeometrySource geometrySourceWithVertices:p.data() count:n],*ns=[SCNGeometrySource geometrySourceWithNormals:norm.data() count:n];
 NSData *cd=[NSData dataWithBytes:colors.data() length:colors.size()*sizeof(float)];
 SCNGeometrySource *cs=[SCNGeometrySource geometrySourceWithData:cd semantic:SCNGeometrySourceSemanticColor vectorCount:n floatComponents:YES componentsPerVector:4 bytesPerComponent:4 dataOffset:0 dataStride:16];
 SCNGeometryElement *e=[SCNGeometryElement geometryElementWithData:[NSData dataWithBytes:ind.data() length:ind.size()*2] primitiveType:SCNGeometryPrimitiveTypeTriangles primitiveCount:ind.size()/3 bytesPerIndex:2];
 SCNGeometry *g=[SCNGeometry geometryWithSources:@[ps,ns,cs] elements:@[e]];g.firstMaterial=mat(0xffffff,0,.92);g.firstMaterial.doubleSided=YES;return g;
}
@interface SJArenaPanel : UIViewController<CBCentralManagerDelegate,CBPeripheralDelegate>
@end
@implementation SJArenaPanel {
 SCNScene *_scene;SCNView *_left,*_right;SCNNode *_head,*_camL,*_camR,*_body,*_legs[2],*_prop,*_plate,*_mag,*_flash,*_arms[6];
 SCNMaterial *_wood,*_dark,*_frame,*_floor;UIView *_renderArea;UILabel *_status;UIButton *_modelButton,*_stereoButton,*_flipButton;
 CADisplayLink *_tick;CBCentralManager *_central;CBPeripheral *_peer;BOOL _closed,_stereo,_compact,_flip,_primed,_a,_b,_headZero,_tagZero,_tagBusy,_tagValid,_tagCalibrate;
 double _lastPacket,_lastAR,_lastTagFrame,_lastTagTime,_prevTime,_phase,_lastStatus;int _sx,_sy;float _touchYaw,_touchPitch;
 SJWall _walls[96];int _wallCount;SJPoint _pos;simd_quatf _q0,_tagQ0,_tagQ;simd_float3 _p0,_tagP0,_tagP;dispatch_queue_t _tagQueue;
}
- (UIButton*)button:(NSString*)title action:(SEL)sel {
 UIButton *b=[UIButton buttonWithType:UIButtonTypeSystem];[b setTitle:title forState:UIControlStateNormal];b.titleLabel.font=[UIFont boldSystemFontOfSize:12];b.backgroundColor=rgb(0x263443);b.layer.cornerRadius=7;[b setTitleColor:UIColor.whiteColor forState:UIControlStateNormal];[b addTarget:self action:sel forControlEvents:UIControlEventTouchUpInside];return b;
}
- (void)viewDidLoad {
 [super viewDidLoad];self.view.backgroundColor=rgb(0x101820);_pos=(SJPoint){-10.5f,7};_tagQueue=dispatch_queue_create("xr.arena.optical",DISPATCH_QUEUE_SERIAL);_tagCalibrate=YES;
 _status=[UILabel new];_status.textColor=UIColor.whiteColor;_status.font=[UIFont monospacedSystemFontOfSize:11 weight:UIFontWeightMedium];_status.numberOfLines=2;_status.text=@"Arena / scanning controller...";
 _modelButton=[self button:@"AR" action:@selector(changeModel)];_stereoButton=[self button:@"Stereo" action:@selector(changeStereo)];_flipButton=[self button:@"Flip Y" action:@selector(flipY)];
 UIStackView *buttons=[[UIStackView alloc]initWithArrangedSubviews:@[_modelButton,_stereoButton,_flipButton,[self button:@"Head zero" action:@selector(recenter)],[self button:@"Grip zero" action:@selector(gripZero)],[self button:@"Close" action:@selector(closeArena)]]];buttons.spacing=5;buttons.distribution=UIStackViewDistributionFillEqually;
 _renderArea=[UIView new];_renderArea.clipsToBounds=YES;_renderArea.backgroundColor=UIColor.blackColor;
 UIStackView *stack=[[UIStackView alloc]initWithArrangedSubviews:@[_status,_renderArea,buttons]];stack.axis=UILayoutConstraintAxisVertical;stack.spacing=4;stack.translatesAutoresizingMaskIntoConstraints=NO;[self.view addSubview:stack];
 UILayoutGuide *safe=self.view.safeAreaLayoutGuide;[NSLayoutConstraint activateConstraints:@[[stack.leadingAnchor constraintEqualToAnchor:safe.leadingAnchor constant:5],[stack.trailingAnchor constraintEqualToAnchor:safe.trailingAnchor constant:-5],[stack.topAnchor constraintEqualToAnchor:safe.topAnchor constant:3],[stack.bottomAnchor constraintEqualToAnchor:safe.bottomAnchor constant:-3],[buttons.heightAnchor constraintEqualToConstant:32],[_status.heightAnchor constraintEqualToConstant:30]]];
 [self makeScene];
 _left=[[SCNView alloc]initWithFrame:CGRectZero];_right=[[SCNView alloc]initWithFrame:CGRectZero];
 for(SCNView *v in @[_left,_right]){v.scene=_scene;v.backgroundColor=UIColor.blackColor;v.antialiasingMode=SCNAntialiasingModeMultisampling2X;v.preferredFramesPerSecond=60;v.autoenablesDefaultLighting=NO;v.playing=YES;[_renderArea addSubview:v];}
 _left.pointOfView=_camL;_right.pointOfView=_camR;_right.hidden=YES;_right.playing=NO;
 UIPanGestureRecognizer *pan=[[UIPanGestureRecognizer alloc]initWithTarget:self action:@selector(pan:)];[_renderArea addGestureRecognizer:pan];
 _central=[[CBCentralManager alloc]initWithDelegate:self queue:dispatch_get_main_queue()];
 _tick=[CADisplayLink displayLinkWithTarget:self selector:@selector(update:)];_tick.preferredFramesPerSecond=60;[_tick addToRunLoop:NSRunLoop.mainRunLoop forMode:NSRunLoopCommonModes];
}
- (void)viewDidLayoutSubviews{[super viewDidLayoutSubviews];CGRect r=_renderArea.bounds;CGFloat w=r.size.width;_left.frame=CGRectMake(0,0,_stereo?w/2:w,r.size.height);_right.frame=CGRectMake(w/2,0,w/2,r.size.height);}
- (void)makeScene {
 _scene=[SCNScene scene];_scene.background.contents=rgb(0x293039);SCNNode *root=_scene.rootNode;
 _wood=mat(0xa58a63);_wood.diffuse.contents=woodTexture();_dark=mat(0x343a40);_frame=mat(0x4c4032);_floor=mat(0x74777a,0,.94);
 box(root,0,-.09,0,28,.18,21,_floor);
 box(root,0,4.3,0,28,.12,21,mat(0x454b52));
 _wallCount=sj_layout(_walls);
 for(int i=0;i<_wallCount;i++){
  SJWall w=_walls[i];SCNMaterial *m=i%6==0?_dark:_wood;box(root,w.x,1.35,w.z,w.w,2.7,w.d,m);
  if(w.w>w.d){for(float x=w.x-w.w*.5f+.07f;x<w.x+w.w*.5f;x+=1.35f)box(root,x,1.35,w.z,.065,2.7,w.d+.035,_frame);box(root,w.x,2.66,w.z,w.w,.08,w.d+.04,_frame);}
  else {for(float z=w.z-w.d*.5f+.07f;z<w.z+w.d*.5f;z+=1.35f)box(root,w.x,1.35,z,w.w+.035,2.7,.065,_frame);box(root,w.x,2.66,w.z,w.w+.04,.08,w.d,_frame);}
 }
 SCNMaterial *crate=mat(0x806747),*steel=mat(0x525c61,.3);
 for(int j=0;j<3;j++)for(int i=0;i<4;i++){
  float x=-14+7*i,z=-10.5+7*j;
  float cx=x+1.25,cz=z+1.25;box(root,cx,.5,cz,1.05,1,1.05,crate,.025);
  for(float dx:{-.4f,.4f})box(root,cx+dx,.5,cz,.08,1.02,1.07,_frame);
  _walls[_wallCount++]=(SJWall){cx,cz,1.05f,1.05f};
  box(root,x+3.5,4.16,z+3.5,3.4,.12,.28,steel);
  SCNMaterial *lamp=mat(0xdde9e9);lamp.emission.contents=rgb(0xaab4bd);box(root,x+3.5,4.04,z+3.5,2.5,.07,.12,lamp);
 }
 for(int i=0;i<=4;i++)box(root,-14+7*i,3.98,0,.20,.40,21,steel);
 SCNLight *ambient=[SCNLight light];ambient.type=SCNLightTypeAmbient;ambient.color=rgb(0xc9d5e1);ambient.intensity=480;SCNNode *an=[SCNNode node];an.light=ambient;[root addChildNode:an];
 SCNLight *sun=[SCNLight light];sun.type=SCNLightTypeDirectional;sun.color=rgb(0xffead0);sun.intensity=1000;SCNNode *sn=[SCNNode node];sn.light=sun;sn.eulerAngles=SCNVector3Make(-1.05,.6,0);[root addChildNode:sn];
 // Original Rook mesh LOD, one visible body and two noninteractive avatars for scale.
 _body=[SCNNode node];[root addChildNode:_body];SCNNode *avatar=[SCNNode node];avatar.eulerAngles=SCNVector3Make(0,M_PI,0);[_body addChildNode:avatar];
 SCNGeometry *torso=rookGeometry(1);if(torso)[avatar addChildNode:[SCNNode nodeWithGeometry:torso]];
 for(int i=0;i<2;i++){SCNNode *leg=[SCNNode node];float x=i==0?.10:-.10;leg.position=SCNVector3Make(x,.89,0);SCNGeometry *g=rookGeometry(i+2);if(g){SCNNode *n=[SCNNode nodeWithGeometry:g];n.position=SCNVector3Make(-x,-.89,0);[leg addChildNode:n];}[avatar addChildNode:leg];_legs[i]=leg;}
 SCNGeometry *full=rookGeometry(0);if(full)for(int i=0;i<2;i++){SCNNode *n=[SCNNode nodeWithGeometry:full];n.position=SCNVector3Make(-3.3+7*i,0,-6);n.eulerAngles=SCNVector3Make(0,.6+i,0);[root addChildNode:n];}
 _head=[SCNNode node];[root addChildNode:_head];_camL=[SCNNode node];_camR=[SCNNode node];
 for(SCNNode *n in @[_camL,_camR]){n.camera=[SCNCamera camera];n.camera.fieldOfView=70;n.camera.zNear=.035;n.camera.zFar=65;[_head addChildNode:n];}
 _prop=[SCNNode node];[_head addChildNode:_prop];[self rebuildProp];
 SCNMaterial *sleeve=mat(0x64684c),*glove=mat(0x34352f);
 for(int i=0;i<6;i++)_arms[i]=capsule(root,i%3==2?.035:.047,i%3==2?.11:.30,i%3==2?glove:sleeve);
}
- (void)rebuildProp {
 for(SCNNode *n in [_prop.childNodes copy])[n removeFromParentNode];
 // Decorative silhouette only: closed game geometry, no internal/mechanical parts or fabrication data.
 SCNMaterial *metal=mat(0x282d32,.53,.46),*poly=mat(_compact?0x22262a:0x857a68,0,.76),*edge=mat(0x3d444b,.28,.55),*orange=mat(0xf47720,0,.47);
 float fore=_compact?.43f:.58f;
 const float receiver[]={-.15,.125,.28,.125,.29,.055,.23,.012,.15,-.004,.10,-.10,-.02,-.10,-.03,-.045,-.15,-.025,-.18,.035};
 profile(_prop,receiver,sizeof(receiver)/sizeof(float)/2,.09,metal,.009);
 const float front[]={.25,.12,fore,.12,fore+.015,.025,.27,.025,.24,.055};
 profile(_prop,front,sizeof(front)/sizeof(float)/2,.087,metal,.008);
 const float grip[]={-.065,-.045,.025,-.07,-.025,-.24,-.105,-.25,-.14,-.20,-.09,-.09};
 profile(_prop,grip,6,.063,poly,.010);
 if(_compact){const float rear[]={-.40,.105,-.15,.105,-.15,.025,-.39,.025,-.42,.048};profile(_prop,rear,5,.073,poly,.012);}
 else{const float stock[]={-.46,.135,-.15,.11,-.17,.035,-.29,.008,-.34,-.12,-.45,-.12,-.48,-.085};profile(_prop,stock,7,.086,poly,.012);}
 // Low-profile surface styling, no functional detail.
 box(_prop,0,.137,-(.24+fore)*.5,.078,.017,fore-.20,edge,.003);
 for(int i=0;i<(_compact?6:10);i++)box(_prop,0,.151,-(.27+i*(fore-.27)/(_compact?6:10)),.08,.009,.018,edge,.002);
 for(float side:{-1.f,1.f})for(int i=0;i<(_compact?3:5);i++)box(_prop,side*.047,.078,-(.28+i*(fore-.28)/(_compact?3:5)),.003,.014,.027,edge,.002);
 _plate=box(_prop,.047,.067,-.045,.006,.035,.096,edge,.004);
 _mag=[SCNNode node];[_prop addChildNode:_mag];const float magazine[]={.10,-.070,.22,-.055,.225,-.16,.26,-.28,.28,-.35,.18,-.37,.14,-.28,.10,-.17};profile(_mag,magazine,8,.062,metal,.008);
 for(float side:{-1.f,1.f})box(_mag,side*.032,-.20,-.17,.004,.18,.018,edge,.003);
 SCNNode *tip=box(_prop,0,.072,-fore-.025,.081,.071,.065,orange,.012);(void)tip;
 _flash=box(_prop,0,.072,-fore-.064,.09,.09,.012,orange,.004);_flash.hidden=YES;
}
- (void)changeModel{_compact=!_compact;[_modelButton setTitle:_compact?@"ARP":@"AR" forState:UIControlStateNormal];[self rebuildProp];}
- (void)changeStereo{_stereo=!_stereo;_right.hidden=!_stereo;_right.playing=_stereo;[_stereoButton setTitle:_stereo?@"Mono":@"Stereo" forState:UIControlStateNormal];[self.view setNeedsLayout];}
- (void)flipY{_flip=!_flip;[_flipButton setTitle:_flip?@"Y flipped":@"Flip Y" forState:UIControlStateNormal];}
- (void)recenter{_headZero=NO;_touchYaw=_touchPitch=0;}
- (void)gripZero{_tagCalibrate=YES;_tagZero=NO;}
- (void)pan:(UIPanGestureRecognizer*)g{CGPoint p=[g translationInView:_renderArea];_touchYaw-=p.x*.006;_touchPitch=sj_clamp(_touchPitch-p.y*.006,-1.25,1.25);[g setTranslation:CGPointZero inView:_renderArea];}
- (void)pulse {
 [_plate removeAllActions];_plate.position=SCNVector3Make(.047,.067,-.045);
 [_plate runAction:[SCNAction sequence:@[[SCNAction moveBy:SCNVector3Make(0,0,.035) duration:.04],[SCNAction moveBy:SCNVector3Make(0,0,-.035) duration:.09]]]];
 _flash.hidden=NO;[_flash removeAllActions];[_flash runAction:[SCNAction sequence:@[[SCNAction waitForDuration:.055],[SCNAction hideAction]]]];
}
- (void)magazine {[_mag removeAllActions];_mag.position=SCNVector3Zero;[_mag runAction:[SCNAction sequence:@[[SCNAction moveBy:SCNVector3Make(0,-.24,0) duration:.24],[SCNAction waitForDuration:.15],[SCNAction moveBy:SCNVector3Make(0,.24,0) duration:.32]]]];}
- (void)sampleTag:(ARFrame*)frame {
 if(_tagBusy||!frame||frame.timestamp==_lastTagFrame)return;
 double now=CACurrentMediaTime();if(now-_lastTagTime<.045)return;_lastTagTime=now;_lastTagFrame=frame.timestamp;_tagBusy=YES;
 simd_quatf rawQ=Q(frame.camera.transform),displayQ=Q(simd_inverse([frame.camera viewMatrixForOrientation:UIInterfaceOrientationLandscapeRight]));
 simd_quatf basis=simd_mul(simd_inverse(displayQ),rawQ);
 dispatch_async(_tagQueue,^{
  @autoreleasepool{
   CVPixelBufferRef pb=frame.capturedImage;double pose[13]={0};int hit=0;
   if(pb&&CVPixelBufferGetPlaneCount(pb)>0&&CVPixelBufferLockBaseAddress(pb,kCVPixelBufferLock_ReadOnly)==kCVReturnSuccess){
    size_t sw=CVPixelBufferGetWidthOfPlane(pb,0),sh=CVPixelBufferGetHeightOfPlane(pb,0),stride=CVPixelBufferGetBytesPerRowOfPlane(pb,0);const uint8_t *src=(const uint8_t*)CVPixelBufferGetBaseAddressOfPlane(pb,0);
    if(src&&sw&&sh){int w=(int)MIN(sw,720),h=(int)lround(sh*(double)w/sw);std::vector<uint8_t> gray(w*h);for(int y=0;y<h;y++)for(int x=0;x<w;x++)gray[y*w+x]=src[(size_t)(y*(double)sh/h)*stride+(size_t)(x*(double)sw/w)];matrix_float3x3 k=frame.camera.intrinsics;hit=sj_apriltag_detect(gray.data(),w,h,k.columns[0].x*w/sw,k.columns[1].y*h/sh,k.columns[2].x*w/sw,k.columns[2].y*h/sh,.048,pose);}
    CVPixelBufferUnlockBaseAddress(pb,kCVPixelBufferLock_ReadOnly);
   }
   simd_float3 p=V(pose[0],-pose[1],-pose[2]);matrix_float3x3 r={V(pose[3],-pose[6],-pose[9]),V(pose[4],-pose[7],-pose[10]),V(pose[5],-pose[8],-pose[11])};
   simd_quatf q=hit?simd_mul(basis,simd_quaternion(r)):simd_quaternion(0,V(0,1,0));p=simd_act(basis,p);
   dispatch_async(dispatch_get_main_queue(),^{self->_tagBusy=NO;if(self->_closed)return;self->_tagValid=hit==1;if(hit==1){self->_tagP=p;self->_tagQ=q;if(!self->_tagZero||self->_tagCalibrate){self->_tagP0=p;self->_tagQ0=q;self->_tagZero=YES;self->_tagCalibrate=NO;}}});
  }
 });
}
- (void)update:(CADisplayLink*)link {
 if(_closed)return;double now=CACurrentMediaTime();float dt=_prevTime?fmin(.045,now-_prevTime):.016;_prevTime=now;
 ARFrame *frame=SJGetArenaFrame();BOOL fresh=NO;simd_quatf q=simd_quaternion(_touchYaw,V(0,1,0));q=simd_mul(q,simd_quaternion(_touchPitch,V(1,0,0)));simd_float3 lean=V(0,0,0);
 if(frame){
  if(frame.timestamp!=_lastAR){_lastAR=frame.timestamp;fresh=YES;}
  // ARKit timestamps are host monotonic; stale data must not be treated as live.
  if(now-frame.timestamp<.65&&frame.camera.trackingState==ARTrackingStateNormal){
   simd_float4x4 m=simd_inverse([frame.camera viewMatrixForOrientation:UIInterfaceOrientationLandscapeRight]);simd_quatf current=Q(m);simd_float3 p=m.columns[3].xyz;
   if(!_headZero){_q0=current;_p0=p;_headZero=YES;}
   q=simd_mul(simd_inverse(_q0),current);lean=simd_act(simd_inverse(_q0),p-_p0);
   lean.x=sj_clamp(lean.x,-.27,.27);lean.z=sj_clamp(lean.z,-.27,.27);lean.y=sj_clamp(lean.y,-.23,.23);
   if(fresh)[self sampleTag:frame];
  }else{frame=nil;_tagValid=NO;_headZero=NO;}
 }
 BOOL live=_lastPacket>0&&now-_lastPacket<.35;if(!live){_sx=_sy=0;_primed=NO;}
 float x=_sx/1000.f,y=(_flip?1:-1)*_sy/1000.f;float len=hypotf(x,y);if(len<.15f)x=y=0;else{float speed=sj_clamp((len-.15f)/.85f,0,1);x=x/len*speed;y=y/len*speed;}
 simd_float3 forward=simd_act(q,V(0,0,-1));float yaw=atan2f(-forward.x,-forward.z);
 if(hypotf(forward.x,forward.z)<.08)yaw=_body.eulerAngles.y;
 float dx=cosf(yaw)*x-sinf(yaw)*y,dz=-sinf(yaw)*x-cosf(yaw)*y;
 SJPoint before=_pos;_pos=sj_move(_pos,dx*1.85f*dt,dz*1.85f*dt,.28,_walls,_wallCount);
 float moved=hypotf(_pos.x-before.x,_pos.z-before.z);_phase+=moved*8;
 _body.position=SCNVector3Make(_pos.x,0,_pos.z);_body.eulerAngles=SCNVector3Make(0,yaw,0);
 float swing=moved>.0001?sin(_phase)*.19f:0;
 _legs[0].eulerAngles=SCNVector3Make(swing,0,0);_legs[1].eulerAngles=SCNVector3Make(-swing,0,0);
 SJPoint eye=sj_move(_pos,lean.x,lean.z,.045f,_walls,_wallCount);
 _head.simdPosition=V(eye.x,1.65f+lean.y,eye.z);_head.simdOrientation=q;
 _camL.position=SCNVector3Make(_stereo?-.032:0,0,0);_camR.position=SCNVector3Make(.032,0,0);
 simd_float3 target=V(.17,-.32,-.45);simd_quatf gripQ=simd_quaternion(0,V(0,1,0));
 BOOL lock=_tagValid&&_tagZero&&now-_lastTagTime<.25;
 if(lock){simd_float3 delta=_tagP-_tagP0;target+=V(sj_clamp(delta.x,-.20,.20),sj_clamp(delta.y,-.20,.20),sj_clamp(delta.z,-.16,.13));gripQ=simd_mul(_tagQ,simd_inverse(_tagQ0));}
 float blend=fminf(1,dt*14);_prop.simdPosition=_prop.simdPosition*(1-blend)+target*blend;_prop.simdOrientation=simd_slerp(_prop.simdOrientation,gripQ,blend);
 for(int i=0;i<2;i++){
  float sign=i==0?1:-1;simd_float3 shoulder=vec([_body convertPosition:SCNVector3Make(sign*.18,1.40,0) toNode:_scene.rootNode]);
  simd_float3 hand=vec([_prop convertPosition:SCNVector3Make(0,-.04,i==0?0:-(_compact?.28:.36)) toNode:_scene.rootNode]);
  simd_float3 elbow=(shoulder+hand)*.5+V(sign*.07,-.10,.06);segment(_arms[i*3],shoulder,elbow,.30);segment(_arms[i*3+1],elbow,hand,.30);segment(_arms[i*3+2],hand+V(0,.035,0),hand-V(0,.035,0),.11);
 }
 if(now-_lastStatus>.15){_lastStatus=now;_status.text=[NSString stringWithFormat:@"ARENA 12 rooms  |  BLE %@  |  %@  |  Grip %@\nSeated test • %@ • button: cosmetic pulse / stick click: virtual mag",live?@"connected":@"waiting",frame?@"AR head":@"touch look",lock?@"optical":@"neutral",_stereo?@"uncorrected stereo":@"mono"];}
}
- (void)scan{if(!_closed&&_central.state==CBManagerStatePoweredOn)[_central scanForPeripheralsWithServices:@[[CBUUID UUIDWithString:ArenaService]] options:nil];}
- (void)centralManagerDidUpdateState:(CBCentralManager*)c{if(c.state==CBManagerStatePoweredOn)[self scan];}
- (void)centralManager:(CBCentralManager*)c didDiscoverPeripheral:(CBPeripheral*)p advertisementData:(NSDictionary*)a RSSI:(NSNumber*)r{if(_closed||_peer)return;_peer=p;[c stopScan];[c connectPeripheral:p options:nil];}
- (void)centralManager:(CBCentralManager*)c didConnectPeripheral:(CBPeripheral*)p{if(_closed){[c cancelPeripheralConnection:p];return;}p.delegate=self;[p discoverServices:@[[CBUUID UUIDWithString:ArenaService]]];}
- (void)lost:(CBPeripheral*)p{if(p!=_peer)return;_peer=nil;_lastPacket=0;_sx=_sy=0;_primed=NO;[self scan];}
- (void)centralManager:(CBCentralManager*)c didFailToConnectPeripheral:(CBPeripheral*)p error:(NSError*)e{[self lost:p];}
- (void)centralManager:(CBCentralManager*)c didDisconnectPeripheral:(CBPeripheral*)p error:(NSError*)e{[self lost:p];}
- (void)peripheral:(CBPeripheral*)p didDiscoverServices:(NSError*)e{if(e){[_central cancelPeripheralConnection:p];return;}for(CBService *s in p.services)if([s.UUID isEqual:[CBUUID UUIDWithString:ArenaService]])[p discoverCharacteristics:@[[CBUUID UUIDWithString:ArenaCharacteristic]] forService:s];}
- (void)peripheral:(CBPeripheral*)p didDiscoverCharacteristicsForService:(CBService*)s error:(NSError*)e{if(e){[_central cancelPeripheralConnection:p];return;}for(CBCharacteristic *c in s.characteristics)if([c.UUID isEqual:[CBUUID UUIDWithString:ArenaCharacteristic]])[p setNotifyValue:YES forCharacteristic:c];}
- (void)peripheral:(CBPeripheral*)p didUpdateValueForCharacteristic:(CBCharacteristic*)c error:(NSError*)e{
 if(_closed||e||c.value.length!=20||![c.UUID isEqual:[CBUUID UUIDWithString:ArenaCharacteristic]])return;const uint8_t *d=(const uint8_t*)c.value.bytes;if(d[7]!=1)return;
 _lastPacket=CACurrentMediaTime();_sx=(int16_t)U16(d+2);_sy=(int16_t)U16(d+4);BOOL a=d[6]&1,b=d[6]&2;if(_primed){if(a&&!_a)[self pulse];if(b&&!_b)[self magazine];}_a=a;_b=b;_primed=YES;
}
- (void)closeArena{_closed=YES;[_tick invalidate];_tick=nil;_left.playing=NO;_right.playing=NO;[_central stopScan];if(_peer)[_central cancelPeripheralConnection:_peer];_peer.delegate=nil;_central.delegate=nil;[self willMoveToParentViewController:nil];[self.view removeFromSuperview];[self removeFromParentViewController];}
@end
@interface SJArenaEntry:NSObject
@property(nonatomic,weak) UIButton *button;
@property(nonatomic,weak) UIViewController *root;
+ (instancetype)shared;
- (void)install;
- (void)open;
@end
@implementation SJArenaEntry
+ (instancetype)shared{static SJArenaEntry *s;static dispatch_once_t once;dispatch_once(&once,^{s=[SJArenaEntry new];});return s;}
+ (void)load{dispatch_async(dispatch_get_main_queue(),^{[NSTimer scheduledTimerWithTimeInterval:1 repeats:YES block:^(NSTimer *t){[[SJArenaEntry shared] install];}];});}
- (void)install{
 UIWindow *w=nil;for(UIScene *s in UIApplication.sharedApplication.connectedScenes){if(![s isKindOfClass:UIWindowScene.class]||s.activationState!=UISceneActivationStateForegroundActive)continue;for(UIWindow *a in ((UIWindowScene*)s).windows)if(a.isKeyWindow){w=a;break;}if(w)break;}
 if(!w)for(UIWindow *a in UIApplication.sharedApplication.windows)if(a.isKeyWindow){w=a;break;}
 UIViewController *r=w.rootViewController;if(!r||!r.isViewLoaded||self.button.superview==r.view)return;
 [self.button removeFromSuperview];self.root=r;UIButton *b=[UIButton buttonWithType:UIButtonTypeSystem];self.button=b;[b setTitle:@"ARENA" forState:UIControlStateNormal];[b setTitleColor:UIColor.whiteColor forState:UIControlStateNormal];b.titleLabel.font=[UIFont boldSystemFontOfSize:12];b.backgroundColor=rgb(0x233d42);b.layer.cornerRadius=9;b.translatesAutoresizingMaskIntoConstraints=NO;[b addTarget:self action:@selector(open) forControlEvents:UIControlEventTouchUpInside];[r.view addSubview:b];UILayoutGuide *safe=r.view.safeAreaLayoutGuide;[NSLayoutConstraint activateConstraints:@[[b.trailingAnchor constraintEqualToAnchor:safe.trailingAnchor constant:-200],[b.bottomAnchor constraintEqualToAnchor:safe.bottomAnchor constant:-8],[b.widthAnchor constraintEqualToConstant:84],[b.heightAnchor constraintEqualToConstant:36]]];
}
- (void)open{UIViewController *r=self.root;if(!r)return;for(UIViewController *c in r.childViewControllers)if([c isKindOfClass:SJArenaPanel.class])return;SJArenaPanel *p=[SJArenaPanel new];[r addChildViewController:p];p.view.frame=r.view.bounds;p.view.autoresizingMask=UIViewAutoresizingFlexibleWidth|UIViewAutoresizingFlexibleHeight;[r.view addSubview:p.view];[p didMoveToParentViewController:r];}
@end
