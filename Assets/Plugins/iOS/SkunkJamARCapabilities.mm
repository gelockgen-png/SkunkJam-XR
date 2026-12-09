#import <Foundation/Foundation.h>
#import <ARKit/ARKit.h>
#import <AVFoundation/AVFoundation.h>

extern "C" int SkunkJamLensKind(void *handle) {
    if (!handle) return 0;
    if (@available(iOS 16.0, *)) {
        ARVideoFormat *format = (__bridge ARVideoFormat *)handle;
        NSString *kind = format.captureDeviceType;
        if ([kind isEqualToString:AVCaptureDeviceTypeBuiltInUltraWideCamera]) return 2;
        if ([kind isEqualToString:AVCaptureDeviceTypeBuiltInWideAngleCamera]) return 1;
    }
    return 0;
}
extern "C" int SkunkJamDepthCapabilities() {
    int result = 0;
    if (@available(iOS 14.0, *)) {
        if ([ARWorldTrackingConfiguration supportsFrameSemantics:ARFrameSemanticSceneDepth]) result |= 1;
    }
    if (@available(iOS 13.0, *)) {
        if ([ARWorldTrackingConfiguration supportsFrameSemantics:ARFrameSemanticPersonSegmentationWithDepth]) result |= 2;
    }
    return result;
}

#import <arpa/inet.h>
#import <netinet/in.h>
#import <string.h>

// Browse a single declared Bonjour service type; no raw multicast socket.
@interface SJMirrorBrowser : NSObject <NSNetServiceBrowserDelegate,NSNetServiceDelegate>
@property(nonatomic,strong) NSNetServiceBrowser *browser;
@property(nonatomic,strong) NSMutableArray<NSNetService *> *services;
@property(nonatomic,copy) NSString *result;
- (void)begin;
- (void)end;
@end
@implementation SJMirrorBrowser
- (void)begin {
    [self end];
    self.result=@"";
    self.services=[NSMutableArray array];
    self.browser=[[NSNetServiceBrowser alloc] init];
    self.browser.delegate=self;
    [self.browser searchForServicesOfType:@"_sjmirror._tcp." inDomain:@"local."];
}
- (void)end {
    [self.browser stop];self.browser.delegate=nil;self.browser=nil;
    for(NSNetService *s in self.services){[s stop];s.delegate=nil;}
    [self.services removeAllObjects];self.result=@"";
}
- (void)netServiceBrowser:(NSNetServiceBrowser *)b didFindService:(NSNetService *)s moreComing:(BOOL)more {
    if(self.services.count>=8)return;
    [self.services addObject:s];s.delegate=self;[s resolveWithTimeout:5.0];
}
- (void)netServiceDidResolveAddress:(NSNetService *)s {
    if(s.port!=8765||self.result.length)return;
    NSDictionary *txt=[NSNetService dictionaryFromTXTRecordData:s.TXTRecordData ?: [NSData data]];
    NSString *code=[[NSString alloc] initWithData:txt[@"code"] ?: [NSData data] encoding:NSUTF8StringEncoding];
    if(code.length!=6||[code rangeOfCharacterFromSet:[[NSCharacterSet decimalDigitCharacterSet] invertedSet]].location!=NSNotFound)return;
    for(NSData *data in s.addresses) {
        if(data.length<sizeof(struct sockaddr_in))continue;
        const struct sockaddr_in *sa=(const struct sockaddr_in *)data.bytes;
        if(sa->sin_family!=AF_INET)continue;
        char addr[INET_ADDRSTRLEN];
        if(!inet_ntop(AF_INET,&sa->sin_addr,addr,sizeof(addr)))continue;
        self.result=[NSString stringWithFormat:@"%s/%@",addr,code];break;
    }
}
@end
static SJMirrorBrowser *sjMirror;
extern "C" void SkunkJamMirrorDiscoverStart() {
    dispatch_async(dispatch_get_main_queue(),^{if(!sjMirror)sjMirror=[[SJMirrorBrowser alloc] init];[sjMirror begin];});
}
extern "C" void SkunkJamMirrorDiscoverStop() {
    dispatch_async(dispatch_get_main_queue(),^{[sjMirror end];});
}
extern "C" int SkunkJamMirrorDiscoverPoll(char *buffer,int length) {
    if(!buffer||length<2)return 0;
    __block NSString *value=nil;
    if([NSThread isMainThread])value=sjMirror.result;
    else dispatch_sync(dispatch_get_main_queue(),^{value=sjMirror.result;});
    if(!value.length)return 0;
    const char *utf8=value.UTF8String;size_t n=strlen(utf8);
    if(n>=(size_t)length)return 0;
    memcpy(buffer,utf8,n+1);return (int)n;
}
