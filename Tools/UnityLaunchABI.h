#pragma once
// Only the two methods actually used by the original exported MainApp/main.mm.
// UnityFramework is loaded dynamically from the unchanged embedded framework.
#import <UIKit/UIKit.h>
#import <Foundation/Foundation.h>
@interface UnityFramework : NSObject
+ (UnityFramework *)getInstance;
- (void)runUIApplicationMainWithArgc:(int)argc argv:(char *[])argv;
@end
