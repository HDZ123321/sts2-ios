#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <objc/runtime.h>

// Runs before main(), which is why the island poller is already scheduling by the time Godot
// boots. The call itself only enqueues work on a background queue, so the early callback does not
// touch ActivityKit (or even the file system) inside +load.
//
// sts2/dummy.cpp calls the same entry point from godot_apple_embedded_plugins_initialize() as a
// second trigger; both are idempotent.
extern void sts2_island_bootstrap(void);

static UIRectEdge sts2_preferredScreenEdgesDeferringSystemGestures(id self, SEL _cmd) {
	return UIRectEdgeAll;
}

static void sts2_patch_view_controller_class(Class cls) {
	if (!cls) {
		return;
	}
	SEL sel = @selector(preferredScreenEdgesDeferringSystemGestures);
	class_replaceMethod(cls, sel, (IMP)sts2_preferredScreenEdgesDeferringSystemGestures, "Q@:");
}

static void sts2_apply_edge_gesture_deferral_on_main(void) {
	const char *knownClasses[] = {
		"GDTViewController",
		"GodotViewController",
		"ViewController"
	};
	for (size_t i = 0; i < sizeof(knownClasses) / sizeof(knownClasses[0]); i++) {
		Class cls = objc_getClass(knownClasses[i]);
		if (cls && [cls isSubclassOfClass:[UIViewController class]]) {
			sts2_patch_view_controller_class(cls);
		}
	}

	if (@available(iOS 13.0, *)) {
		for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
			if (![scene isKindOfClass:[UIWindowScene class]]) {
				continue;
			}
			UIWindowScene *windowScene = (UIWindowScene *)scene;
			for (UIWindow *window in windowScene.windows) {
				UIViewController *vc = window.rootViewController;
				while (vc != nil) {
					sts2_patch_view_controller_class([vc class]);
					[vc setNeedsUpdateOfScreenEdgesDeferringSystemGestures];
					vc = vc.presentedViewController;
				}
			}
		}
	}
}

static void sts2_install_ios_experience_hooks(void) {
	static dispatch_once_t onceToken;
	dispatch_once(&onceToken, ^{
		NSNotificationCenter *center = [NSNotificationCenter defaultCenter];
		[center addObserverForName:UIApplicationDidBecomeActiveNotification
		                    object:nil
		                     queue:[NSOperationQueue mainQueue]
		                usingBlock:^(__unused NSNotification *note) {
			sts2_apply_edge_gesture_deferral_on_main();
		}];
		dispatch_async(dispatch_get_main_queue(), ^{
			sts2_apply_edge_gesture_deferral_on_main();
		});
	});
}

// Lightweight, zero-NSLog native Taptic Engine entry point resolved dynamically from C# via
// NativeLibrary.TryGetExport(NativeLibrary.GetMainProgramHandle(), "sts2_ios_haptic", ...).
// Avoiding Godot 4.5.1's Input.VibrateHandheld prevents the unconditional NSLog in apple_embedded.mm.
// kind: 0 = selection tick, 1 = light impact, 2 = medium impact, 3 = rigid impact.
static void sts2_trigger_haptic_on_main(int kind) {
	static CFTimeInterval lastFireTime = 0.0;
	CFTimeInterval now = CFAbsoluteTimeGetCurrent();
	if (now - lastFireTime < 0.012) {
		return;
	}
	lastFireTime = now;

	static UISelectionFeedbackGenerator *selectionGen = nil;
	static UIImpactFeedbackGenerator *lightGen = nil;
	static UIImpactFeedbackGenerator *mediumGen = nil;
	static UIImpactFeedbackGenerator *rigidGen = nil;

	switch (kind) {
		case 0:
			if (!selectionGen) {
				selectionGen = [[UISelectionFeedbackGenerator alloc] init];
			}
			[selectionGen selectionChanged];
			[selectionGen prepare];
			break;
		case 2:
			if (!mediumGen) {
				mediumGen = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleMedium];
			}
			[mediumGen impactOccurred];
			[mediumGen prepare];
			break;
		case 3:
			if (!rigidGen) {
				if (@available(iOS 13.0, *)) {
					rigidGen = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleRigid];
				} else {
					rigidGen = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleMedium];
				}
			}
			[rigidGen impactOccurred];
			[rigidGen prepare];
			break;
		case 1:
		default:
			if (!lightGen) {
				lightGen = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleLight];
			}
			[lightGen impactOccurred];
			[lightGen prepare];
			break;
	}
}

__attribute__((visibility("default"), used))
void sts2_ios_haptic(int kind) {
	if ([NSThread isMainThread]) {
		sts2_trigger_haptic_on_main(kind);
	} else {
		dispatch_async(dispatch_get_main_queue(), ^{
			sts2_trigger_haptic_on_main(kind);
		});
	}
}

@interface Sts2IslandBootstrap : NSObject
@end

@implementation Sts2IslandBootstrap

+ (void)load {
	sts2_island_bootstrap();
	sts2_install_ios_experience_hooks();
}

@end
