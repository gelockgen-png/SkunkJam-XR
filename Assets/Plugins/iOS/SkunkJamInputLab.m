#import <Foundation/Foundation.h>
#import <CoreBluetooth/CoreBluetooth.h>
#import <QuartzCore/QuartzCore.h>
#include <stdint.h>
#include <string.h>
// Dedicated BLE queue, packet age and automatic recovery for the existing controller protocol.
static NSString *const Service=@"6b8a1001-6c7e-4c19-a830-5a6a6a1b0001",*const Characteristic=@"6b8a1002-6c7e-4c19-a830-5a6a6a1b0001";
static int16_t read16(const uint8_t *p){return (int16_t)((uint16_t)p[0]|((uint16_t)p[1]<<8));}
static dispatch_queue_t Queue(void){static dispatch_queue_t q;static dispatch_once_t once;dispatch_once(&once,^{q=dispatch_queue_create("com.skunkjam.ble",DISPATCH_QUEUE_SERIAL);});return q;}
@interface SJGameInput:NSObject<CBCentralManagerDelegate,CBPeripheralDelegate>
@property(nonatomic,strong) CBCentralManager *central;
@property(nonatomic,strong) CBPeripheral *peer;
@property(nonatomic,strong) dispatch_source_t watchdog;
@property(nonatomic,assign) BOOL running;
-(void)start;-(void)stop;-(void)scan;-(void)checkLink;-(int)copy:(int32_t*)out;-(int)status;
@end
@implementation SJGameInput {
 int32_t _values[13];uint32_t _epoch;double _last,_connectAt,_cancelAt;BOOL _primed,_a,_b,_cancelPending;int _status;
}
-(void)clear:(int)state {@synchronized(self){_last=0;_primed=NO;_status=state;memset(_values,0,sizeof _values);_values[12]=(int32_t)++_epoch;}}
-(void)start {
 if(self.running)return;self.running=YES;[self clear:1];self.central=[[CBCentralManager alloc]initWithDelegate:self queue:Queue()];
 self.watchdog=dispatch_source_create(DISPATCH_SOURCE_TYPE_TIMER,0,0,Queue());
 dispatch_source_set_timer(self.watchdog,dispatch_time(DISPATCH_TIME_NOW,250*NSEC_PER_MSEC),250*NSEC_PER_MSEC,25*NSEC_PER_MSEC);
 __weak SJGameInput *weakSelf=self;dispatch_source_set_event_handler(self.watchdog,^{[weakSelf checkLink];});dispatch_resume(self.watchdog);
}
-(void)stop {
 self.running=NO;if(self.watchdog){dispatch_source_cancel(self.watchdog);self.watchdog=nil;}
 [self.central stopScan];if(self.peer)[self.central cancelPeripheralConnection:self.peer];
 self.peer.delegate=nil;self.central.delegate=nil;self.peer=nil;self.central=nil;_cancelPending=NO;[self clear:0];
}
-(void)scan {
 if(self.running&&self.central.state==CBManagerStatePoweredOn&&!self.peer&&!self.central.isScanning)[self.central scanForPeripheralsWithServices:@[[CBUUID UUIDWithString:Service]] options:nil];
}
-(void)checkLink {
 if(!self.running||self.central.state!=CBManagerStatePoweredOn)return;
 double now=CACurrentMediaTime();
 if(!self.peer){[self scan];return;}
 if(_cancelPending){if(now-_cancelAt>2){self.peer.delegate=nil;self.central.delegate=nil;self.peer=nil;self.central=nil;_cancelPending=NO;[self clear:4];self.central=[[CBCentralManager alloc]initWithDelegate:self queue:Queue()];}return;}
 double last;@synchronized(self){last=_last;}
 if((last>0&&now-last>2.5)||(!last&&now-_connectAt>5.0)){
  _cancelPending=YES;_cancelAt=now;[self clear:4];[self.central cancelPeripheralConnection:self.peer];
 }
}
-(void)centralManagerDidUpdateState:(CBCentralManager*)c {
 if(c!=self.central)return;
 if(c.state==CBManagerStatePoweredOn){[self clear:1];[self scan];}
 else {self.peer.delegate=nil;self.peer=nil;_cancelPending=NO;[self clear:0];}
}
-(void)centralManager:(CBCentralManager*)c didDiscoverPeripheral:(CBPeripheral*)p advertisementData:(NSDictionary*)d RSSI:(NSNumber*)r {
 if(c!=self.central||!self.running||self.peer)return;self.peer=p;_connectAt=CACurrentMediaTime();_cancelPending=NO;[self clear:1];[c stopScan];[c connectPeripheral:p options:nil];
}
-(void)centralManager:(CBCentralManager*)c didConnectPeripheral:(CBPeripheral*)p {
 if(c!=self.central||!self.running||p!=self.peer||_cancelPending){[c cancelPeripheralConnection:p];return;}
 p.delegate=self;_connectAt=CACurrentMediaTime();[p discoverServices:@[[CBUUID UUIDWithString:Service]]];
}
-(void)lost:(CBPeripheral*)p {if(p!=self.peer)return;p.delegate=nil;self.peer=nil;_cancelPending=NO;[self clear:4];[self scan];}
-(void)centralManager:(CBCentralManager*)c didFailToConnectPeripheral:(CBPeripheral*)p error:(NSError*)e {if(c==self.central)[self lost:p];}
-(void)centralManager:(CBCentralManager*)c didDisconnectPeripheral:(CBPeripheral*)p error:(NSError*)e {if(c==self.central)[self lost:p];}
-(void)restartPeer:(CBPeripheral*)p {if(p!=self.peer||_cancelPending)return;_cancelPending=YES;_cancelAt=CACurrentMediaTime();[self clear:4];[self.central cancelPeripheralConnection:p];}
-(void)peripheral:(CBPeripheral*)p didDiscoverServices:(NSError*)e {
 if(!self.running||p!=self.peer||_cancelPending)return;
 if(!e)for(CBService *s in p.services)if([s.UUID isEqual:[CBUUID UUIDWithString:Service]]){[p discoverCharacteristics:@[[CBUUID UUIDWithString:Characteristic]] forService:s];return;}
 [self restartPeer:p];
}
-(void)peripheral:(CBPeripheral*)p didDiscoverCharacteristicsForService:(CBService*)s error:(NSError*)e {
 if(!self.running||p!=self.peer||_cancelPending)return;
 if(!e)for(CBCharacteristic *c in s.characteristics)if([c.UUID isEqual:[CBUUID UUIDWithString:Characteristic]]){[p setNotifyValue:YES forCharacteristic:c];return;}
 [self restartPeer:p];
}
-(void)peripheral:(CBPeripheral*)p didUpdateNotificationStateForCharacteristic:(CBCharacteristic*)c error:(NSError*)e {if(e||!c.isNotifying)[self restartPeer:p];}
-(void)peripheral:(CBPeripheral*)p didUpdateValueForCharacteristic:(CBCharacteristic*)c error:(NSError*)e {
 if(!self.running||p!=self.peer||_cancelPending||e||c.value.length!=20||![c.UUID isEqual:[CBUUID UUIDWithString:Characteristic]])return;
 const uint8_t *d=c.value.bytes;if(d[7]!=1)return;
 @synchronized(self){
  double now=CACurrentMediaTime();BOOL a=(d[6]&1)!=0,b=(d[6]&2)!=0;
  if(!_primed||now-_last>.18){_primed=YES;_values[12]=(int32_t)++_epoch;}else{if(a&&!_a)_values[10]++;if(b&&!_b)_values[11]++;}
  _a=a;_b=b;_last=now;_status=2;_values[0]=(uint16_t)read16(d);_values[1]=read16(d+2);_values[2]=read16(d+4);_values[3]=d[6];for(int i=0;i<6;i++)_values[4+i]=read16(d+8+i*2);
 }
}
-(int)copy:(int32_t*)out {@synchronized(self){if(!out||!_last||CACurrentMediaTime()-_last>.18)return 0;memcpy(out,_values,sizeof _values);return 1;}}
-(int)status {@synchronized(self){return _status==2&&CACurrentMediaTime()-_last>.18?3:_status;}}
@end
static SJGameInput *sharedInput(void){static SJGameInput *input;static dispatch_once_t once;dispatch_once(&once,^{input=[SJGameInput new];});return input;}
__attribute__((visibility("default"))) void SJGameStart(void){dispatch_async(Queue(),^{[sharedInput() start];});}
__attribute__((visibility("default"))) void SJGameStop(void){dispatch_async(Queue(),^{[sharedInput() stop];});}
__attribute__((visibility("default"))) int SJGameRead(int32_t *out){return [sharedInput() copy:out];}
__attribute__((visibility("default"))) int SJGameStatus(void){return [sharedInput() status];}
