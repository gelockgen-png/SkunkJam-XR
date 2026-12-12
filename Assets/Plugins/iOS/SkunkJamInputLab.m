#import <UIKit/UIKit.h>
#import <CoreBluetooth/CoreBluetooth.h>
#import <QuartzCore/QuartzCore.h>
#include <stdint.h>
#include <math.h>

static NSString *const Svc=@"6b8a1001-6c7e-4c19-a830-5a6a6a1b0001";
static NSString *const Chr=@"6b8a1002-6c7e-4c19-a830-5a6a6a1b0001";
static int16_t read16(const uint8_t *p){return (int16_t)((uint16_t)p[0]|((uint16_t)p[1]<<8));}

@interface SJInputPanel : UIViewController<CBCentralManagerDelegate,CBPeripheralDelegate>
@end
@implementation SJInputPanel {
 CBCentralManager *_central; CBPeripheral *_peer; UILabel *_status,*_values,*_result; NSArray<UILabel*> *_tiles;
 NSTimer *_watch; double _lastPacket,_rateStart; int _count,_index,_presses,_clicks; BOOL _a,_b,_latched,_closed,_primed; uint16_t _previousSeq; unsigned _missed; double _hz;
}
- (UILabel*)label:(CGFloat)s {
 UILabel *l=[UILabel new];l.textColor=UIColor.whiteColor;l.numberOfLines=0;l.font=[UIFont monospacedSystemFontOfSize:s weight:UIFontWeightMedium];return l;
}
- (void)viewDidLoad {
 [super viewDidLoad];self.view.backgroundColor=[UIColor colorWithRed:.05 green:.075 blue:.11 alpha:1];
 UILabel *title=[self label:18];title.text=@"SKUNKJAM  /  INPUT LAB";
 UIButton *close=[UIButton buttonWithType:UIButtonTypeSystem];[close setTitle:@"Close ×" forState:UIControlStateNormal];[close addTarget:self action:@selector(closePanel) forControlEvents:UIControlEventTouchUpInside];
 UIStackView *head=[[UIStackView alloc]initWithArrangedSubviews:@[title,close]];head.spacing=12;
 _status=[self label:14];_status.text=@"Starting Bluetooth…";_status.textColor=UIColor.systemOrangeColor;
 _values=[self label:13];_values.text=@"Waiting for controller data";
 _result=[self label:14];_result.text=@"Move stick to highlight; button selects.";
 NSMutableArray *tiles=[NSMutableArray array];for(NSString *name in @[@"A",@"B",@"C",@"D"]){UILabel *l=[self label:24];l.text=name;l.textAlignment=NSTextAlignmentCenter;l.layer.cornerRadius=12;l.clipsToBounds=YES;[l.heightAnchor constraintGreaterThanOrEqualToConstant:50].active=YES;[tiles addObject:l];}_tiles=tiles;
 UIStackView *grid=[[UIStackView alloc]initWithArrangedSubviews:_tiles];grid.axis=UILayoutConstraintAxisHorizontal;grid.distribution=UIStackViewDistributionFillEqually;grid.spacing=8;
 UIStackView *stack=[[UIStackView alloc]initWithArrangedSubviews:@[head,_status,grid,_result,_values]];stack.axis=UILayoutConstraintAxisVertical;stack.spacing=12;stack.translatesAutoresizingMaskIntoConstraints=NO;[self.view addSubview:stack];
 UILayoutGuide *safe=self.view.safeAreaLayoutGuide;[NSLayoutConstraint activateConstraints:@[[stack.leadingAnchor constraintEqualToAnchor:safe.leadingAnchor constant:16],[stack.trailingAnchor constraintEqualToAnchor:safe.trailingAnchor constant:-16],[stack.topAnchor constraintEqualToAnchor:safe.topAnchor constant:8],[stack.bottomAnchor constraintLessThanOrEqualToAnchor:safe.bottomAnchor constant:-8]]];
 [self highlight];_rateStart=CACurrentMediaTime();_central=[[CBCentralManager alloc]initWithDelegate:self queue:dispatch_get_main_queue()];
 __weak SJInputPanel *weak=self;_watch=[NSTimer scheduledTimerWithTimeInterval:.2 repeats:YES block:^(NSTimer *t){SJInputPanel *s=weak;if(!s){[t invalidate];return;}[s watchdog];}];
}
- (void)highlight {for(int i=0;i<4;i++)_tiles[i].backgroundColor=i==_index?[UIColor colorWithRed:.12 green:.45 blue:.67 alpha:1]:[UIColor colorWithWhite:.18 alpha:1];}
- (void)watchdog {if(_closed)return;if(_lastPacket>0 && CACurrentMediaTime()-_lastPacket>.5){_status.text=@"STALE / waiting for packets";_status.textColor=UIColor.systemOrangeColor;_values.text=@"No recent controller data";_primed=NO;_latched=YES;_lastPacket=0;}}
- (void)scan {if(_closed||_central.state!=CBManagerStatePoweredOn)return;_status.text=@"Scanning for SkunkJam Input…";_status.textColor=UIColor.systemOrangeColor;[_central scanForPeripheralsWithServices:@[[CBUUID UUIDWithString:Svc]] options:nil];}
- (void)centralManagerDidUpdateState:(CBCentralManager*)c {if(_closed)return;if(c.state==CBManagerStatePoweredOn)[self scan];else{_status.text=c.state==CBManagerStateUnauthorized?@"Allow Bluetooth in iOS Settings":@"Bluetooth unavailable / turn it on";_primed=NO;}}
- (void)centralManager:(CBCentralManager*)c didDiscoverPeripheral:(CBPeripheral*)p advertisementData:(NSDictionary*)d RSSI:(NSNumber*)r {if(_closed||_peer)return;_peer=p;[c stopScan];_status.text=@"Connecting…";[c connectPeripheral:p options:nil];}
- (void)centralManager:(CBCentralManager*)c didConnectPeripheral:(CBPeripheral*)p {if(_closed){[c cancelPeripheralConnection:p];return;}p.delegate=self;[p discoverServices:@[[CBUUID UUIDWithString:Svc]]];}
- (void)resetPeer:(CBPeripheral*)p {if(p!=_peer)return;_peer=nil;_primed=NO;_lastPacket=0;_count=0;_missed=0;_rateStart=CACurrentMediaTime();_values.text=@"Waiting for controller data";[self scan];}
- (void)centralManager:(CBCentralManager*)c didFailToConnectPeripheral:(CBPeripheral*)p error:(NSError*)e {[self resetPeer:p];}
- (void)centralManager:(CBCentralManager*)c didDisconnectPeripheral:(CBPeripheral*)p error:(NSError*)e {[self resetPeer:p];}
- (void)peripheral:(CBPeripheral*)p didDiscoverServices:(NSError*)e {if(_closed)return;if(e){[_central cancelPeripheralConnection:p];return;}for(CBService *s in p.services)if([s.UUID isEqual:[CBUUID UUIDWithString:Svc]])[p discoverCharacteristics:@[[CBUUID UUIDWithString:Chr]] forService:s];}
- (void)peripheral:(CBPeripheral*)p didDiscoverCharacteristicsForService:(CBService*)s error:(NSError*)e {if(_closed)return;if(e){[_central cancelPeripheralConnection:p];return;}for(CBCharacteristic *c in s.characteristics)if([c.UUID isEqual:[CBUUID UUIDWithString:Chr]])[p setNotifyValue:YES forCharacteristic:c];}
- (void)peripheral:(CBPeripheral*)p didUpdateNotificationStateForCharacteristic:(CBCharacteristic*)c error:(NSError*)e {if(_closed)return;if(e||!c.isNotifying){[_central cancelPeripheralConnection:p];return;}_status.text=@"Subscribed / waiting for data";}
- (void)peripheral:(CBPeripheral*)p didUpdateValueForCharacteristic:(CBCharacteristic*)c error:(NSError*)e {
 if(_closed||e||c.value.length!=20||![c.UUID isEqual:[CBUUID UUIDWithString:Chr]])return;const uint8_t *d=c.value.bytes;if(d[7]!=1)return;
 uint16_t seq=(uint16_t)read16(d);int x=read16(d+2),y=read16(d+4);BOOL a=d[6]&1,b=d[6]&2,imu=d[6]&4;
 double now=CACurrentMediaTime();_lastPacket=now;_count++;if(_primed){uint16_t gap=seq-_previousSeq;if(gap>0&&gap<1000)_missed+=gap-1;}else{_a=a;_b=b;_latched=YES;_primed=YES;}_previousSeq=seq;
 if(abs(x)<250&&abs(y)<250)_latched=NO;
 if(!_latched&&(abs(x)>600||abs(y)>600)){int step=abs(x)>=abs(y)?(x>0?1:-1):(y>0?1:-1);_index=(_index+step+4)%4;_latched=YES;[self highlight];}
 if(a&&!_a){_presses++;_result.text=[NSString stringWithFormat:@"Selected %@   |   total %d",_tiles[_index].text,_presses];}
 if(b&&!_b){_clicks++;_result.text=[NSString stringWithFormat:@"Joystick click   |   total %d",_clicks];}
 _a=a;_b=b;if(now-_rateStart>=1){_hz=_count/(now-_rateStart);_count=0;_rateStart=now;}
 _status.text=@"CONNECTED / live BLE";_status.textColor=UIColor.systemGreenColor;
 _values.text=[NSString stringWithFormat:@"X %+d   Y %+d   Button %@   Click %@\nIMU %@  |  Gyro raw %d %d %d\nAccel raw %d %d %d\nPackets %.1f Hz  |  Sequence gaps %u",x,y,a?@"ON":@"off",b?@"ON":@"off",imu?@"OK":@"missing",read16(d+8),read16(d+10),read16(d+12),read16(d+14),read16(d+16),read16(d+18),_hz,_missed];
}
- (void)closePanel {_closed=YES;[_watch invalidate];_watch=nil;[_central stopScan];if(_peer)[_central cancelPeripheralConnection:_peer];_peer.delegate=nil;_central.delegate=nil;[self willMoveToParentViewController:nil];[self.view removeFromSuperview];[self removeFromParentViewController];}
@end

@interface SJInputEntry:NSObject
@property(nonatomic,weak) UIButton *button;
@property(nonatomic,weak) UIViewController *root;
+ (instancetype)shared;
- (void)install;
- (void)open;
@end
@implementation SJInputEntry
+ (instancetype)shared {static SJInputEntry *s;static dispatch_once_t once;dispatch_once(&once,^{s=[SJInputEntry new];});return s;}
+ (void)load {dispatch_async(dispatch_get_main_queue(),^{[NSTimer scheduledTimerWithTimeInterval:1 repeats:YES block:^(NSTimer *t){[[SJInputEntry shared] install];}];});}
- (void)install {UIWindow *w=nil;for(UIScene *scene in UIApplication.sharedApplication.connectedScenes){if(![scene isKindOfClass:UIWindowScene.class]||scene.activationState!=UISceneActivationStateForegroundActive)continue;for(UIWindow *a in ((UIWindowScene*)scene).windows)if(a.isKeyWindow){w=a;break;}if(w)break;}if(!w)for(UIWindow *a in UIApplication.sharedApplication.windows)if(a.isKeyWindow){w=a;break;}UIViewController *root=w.rootViewController;if(!root||!root.isViewLoaded||self.button.superview==root.view)return;[self.button removeFromSuperview];self.root=root;UIButton *b=[UIButton buttonWithType:UIButtonTypeSystem];self.button=b;[b setTitle:@"INPUT LAB" forState:UIControlStateNormal];[b setTitleColor:UIColor.whiteColor forState:UIControlStateNormal];b.titleLabel.font=[UIFont boldSystemFontOfSize:12];b.backgroundColor=[UIColor colorWithRed:.08 green:.15 blue:.20 alpha:.9];b.layer.cornerRadius=9;b.translatesAutoresizingMaskIntoConstraints=NO;[b addTarget:self action:@selector(open) forControlEvents:UIControlEventTouchUpInside];[root.view addSubview:b];UILayoutGuide *safe=root.view.safeAreaLayoutGuide;[NSLayoutConstraint activateConstraints:@[[b.trailingAnchor constraintEqualToAnchor:safe.trailingAnchor constant:-100],[b.bottomAnchor constraintEqualToAnchor:safe.bottomAnchor constant:-8],[b.widthAnchor constraintEqualToConstant:92],[b.heightAnchor constraintEqualToConstant:36]]];}
- (void)open {UIViewController *root=self.root;if(!root)return;for(UIViewController *c in root.childViewControllers)if([c isKindOfClass:SJInputPanel.class])return;SJInputPanel *p=[SJInputPanel new];[root addChildViewController:p];p.view.frame=root.view.bounds;p.view.autoresizingMask=UIViewAutoresizingFlexibleWidth|UIViewAutoresizingFlexibleHeight;[root.view addSubview:p.view];[p didMoveToParentViewController:root];}
@end
