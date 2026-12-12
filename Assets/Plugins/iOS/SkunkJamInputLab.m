#import <Foundation/Foundation.h>
#import <CoreBluetooth/CoreBluetooth.h>
#import <QuartzCore/QuartzCore.h>
#include <stdint.h>
#include <string.h>
static NSString *const Service=@"6b8a1001-6c7e-4c19-a830-5a6a6a1b0001",*const Characteristic=@"6b8a1002-6c7e-4c19-a830-5a6a6a1b0001";
static int16_t read16(const uint8_t *p){return (int16_t)((uint16_t)p[0]|((uint16_t)p[1]<<8));}
@interface SJGameInput:NSObject<CBCentralManagerDelegate,CBPeripheralDelegate>
@property(nonatomic,strong) CBCentralManager *central;
@property(nonatomic,strong) CBPeripheral *peer;
@property(nonatomic,assign) BOOL running;
-(void)start;-(void)stop;-(void)scan;-(int)copy:(int32_t*)out;
@end
@implementation SJGameInput {
 int32_t _values[12];double _last;BOOL _primed,_a,_b;
}
-(void)clear {@synchronized(self){_last=0;_primed=NO;memset(_values,0,sizeof _values);}}
-(void)start {if(self.running)return;self.running=YES;[self clear];self.central=[[CBCentralManager alloc]initWithDelegate:self queue:dispatch_get_main_queue()];}
-(void)stop {self.running=NO;[self.central stopScan];if(self.peer)[self.central cancelPeripheralConnection:self.peer];self.peer.delegate=nil;self.central.delegate=nil;self.peer=nil;self.central=nil;[self clear];}
-(void)scan {if(self.running&&self.central.state==CBManagerStatePoweredOn)[self.central scanForPeripheralsWithServices:@[[CBUUID UUIDWithString:Service]] options:nil];}
-(void)centralManagerDidUpdateState:(CBCentralManager*)c {if(c.state==CBManagerStatePoweredOn)[self scan];else [self clear];}
-(void)centralManager:(CBCentralManager*)c didDiscoverPeripheral:(CBPeripheral*)p advertisementData:(NSDictionary*)d RSSI:(NSNumber*)r {if(!self.running||self.peer)return;self.peer=p;[c stopScan];[c connectPeripheral:p options:nil];}
-(void)centralManager:(CBCentralManager*)c didConnectPeripheral:(CBPeripheral*)p {if(!self.running||p!=self.peer){[c cancelPeripheralConnection:p];return;}p.delegate=self;[p discoverServices:@[[CBUUID UUIDWithString:Service]]];}
-(void)lost:(CBPeripheral*)p {if(p!=self.peer)return;self.peer=nil;[self clear];[self scan];}
-(void)centralManager:(CBCentralManager*)c didFailToConnectPeripheral:(CBPeripheral*)p error:(NSError*)e {[self lost:p];}
-(void)centralManager:(CBCentralManager*)c didDisconnectPeripheral:(CBPeripheral*)p error:(NSError*)e {[self lost:p];}
-(void)peripheral:(CBPeripheral*)p didDiscoverServices:(NSError*)e {if(!self.running||p!=self.peer)return;if(e){[self.central cancelPeripheralConnection:p];return;}for(CBService *s in p.services)if([s.UUID isEqual:[CBUUID UUIDWithString:Service]])[p discoverCharacteristics:@[[CBUUID UUIDWithString:Characteristic]] forService:s];}
-(void)peripheral:(CBPeripheral*)p didDiscoverCharacteristicsForService:(CBService*)s error:(NSError*)e {if(!self.running||p!=self.peer)return;if(e){[self.central cancelPeripheralConnection:p];return;}for(CBCharacteristic *c in s.characteristics)if([c.UUID isEqual:[CBUUID UUIDWithString:Characteristic]])[p setNotifyValue:YES forCharacteristic:c];}
-(void)peripheral:(CBPeripheral*)p didUpdateNotificationStateForCharacteristic:(CBCharacteristic*)c error:(NSError*)e {if(e||!c.isNotifying)[self.central cancelPeripheralConnection:p];}
-(void)peripheral:(CBPeripheral*)p didUpdateValueForCharacteristic:(CBCharacteristic*)c error:(NSError*)e {
 if(!self.running||p!=self.peer||e||c.value.length!=20||![c.UUID isEqual:[CBUUID UUIDWithString:Characteristic]])return;const uint8_t *d=c.value.bytes;if(d[7]!=1)return;
 @synchronized(self){BOOL a=(d[6]&1)!=0,b=(d[6]&2)!=0;if(!_primed||CACurrentMediaTime()-_last>.35){_primed=YES;}else{if(a&&!_a)_values[10]++;if(b&&!_b)_values[11]++;}_a=a;_b=b;_last=CACurrentMediaTime();_values[0]=(uint16_t)read16(d);_values[1]=read16(d+2);_values[2]=read16(d+4);_values[3]=d[6];for(int i=0;i<6;i++)_values[4+i]=read16(d+8+i*2);}
}
-(int)copy:(int32_t*)out {@synchronized(self){if(!out||!_last||CACurrentMediaTime()-_last>.35)return 0;memcpy(out,_values,sizeof _values);return 1;}}
@end
static SJGameInput *input;
static SJGameInput *sharedInput(void){static dispatch_once_t once;dispatch_once(&once,^{input=[SJGameInput new];});return input;}
__attribute__((visibility("default"))) void SJGameStart(void){dispatch_async(dispatch_get_main_queue(),^{[sharedInput() start];});}
__attribute__((visibility("default"))) void SJGameStop(void){dispatch_async(dispatch_get_main_queue(),^{[sharedInput() stop];});}
__attribute__((visibility("default"))) int SJGameRead(int32_t *out){return [sharedInput() copy:out];}
