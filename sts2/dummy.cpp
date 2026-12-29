/**************************************************************************/
/*  dummy.cpp                                                             */
/**************************************************************************/
/*                         This file is part of:                          */
/*                             GODOT ENGINE                               */
/*                        https://godotengine.org                         */
/**************************************************************************/
/* Copyright (c) 2014-present Godot Engine contributors (see AUTHORS.md). */
/* Copyright (c) 2007-2014 Juan Linietsky, Ariel Manzur.                  */
/*                                                                        */
/* Permission is hereby granted, free of charge, to any person obtaining  */
/* a copy of this software and associated documentation files (the        */
/* "Software"), to deal in the Software without restriction, including    */
/* without limitation the rights to use, copy, modify, merge, publish,    */
/* distribute, sublicense, and/or sell copies of the Software, and to     */
/* permit persons to whom the Software is furnished to do so, subject to  */
/* the following conditions:                                              */
/*                                                                        */
/* The above copyright notice and this permission notice shall be         */
/* included in all copies or substantial portions of the Software.        */
/*                                                                        */
/* THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,        */
/* EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF     */
/* MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. */
/* IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY   */
/* CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,   */
/* TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE      */
/* SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.                 */
/**************************************************************************/


// Godot Plugins
void godot_apple_embedded_plugins_initialize();
void godot_apple_embedded_plugins_deinitialize();
// Exported Plugins

// sts2: the Dynamic Island Live Activity bridge (sts2/island/*.swift) and native iOS haptics /
// edge-gesture deferral hooks (sts2/island/Sts2IslandBootstrap.m).
extern "C" void sts2_island_bootstrap(void);
extern "C" void sts2_ios_haptic(int kind);

// Use Plugins
void godot_apple_embedded_plugins_initialize() {
	sts2_island_bootstrap();
	// Retain sts2_ios_haptic against dead-stripping so C# NativeAOT can resolve it via dlsym(RTLD_DEFAULT).
	volatile void *keep_haptic_symbol = (void *)&sts2_ios_haptic;
	(void)keep_haptic_symbol;
}

void godot_apple_embedded_plugins_deinitialize() {
}


