
#pragma once

#include <stdint.h>

#ifdef LOOPWALL_ENGINE_EXPORTS
    #define LOOPWALL_API __declspec(dllexport)
#else
    #define LOOPWALL_API __declspec(dllimport)
#endif

#define LOOPWALL_CALL __cdecl

#ifdef __cplusplus
extern "C" {
#endif


// Opaque native engine handle.
typedef struct LoopWallEngineHandle LoopWallEngineHandle;
typedef struct LoopWallD3DRenderer LoopWallD3DRenderer;


// Called whenever a video frame has been decoded.
typedef void (LOOPWALL_CALL *LoopWallFrameCallback)(
    const uint8_t* pixels,
    uint32_t width,
    uint32_t height,
    uint32_t stride,
    int64_t presentationTimeHns,
    void* userData
);


// Called when the native engine encounters an error.
typedef void (LOOPWALL_CALL *LoopWallErrorCallback)(
    const wchar_t* message,
    void* userData
);


// Returns the native engine version.
LOOPWALL_API const wchar_t* LOOPWALL_CALL
LoopWallEngine_GetVersion();


// Creates a native engine instance.
LOOPWALL_API int32_t LOOPWALL_CALL
LoopWallEngine_Create(
    LoopWallEngineHandle** engine
);


// Releases the engine and its resources.
LOOPWALL_API void LOOPWALL_CALL
LoopWallEngine_Destroy(
    LoopWallEngineHandle* engine
);


// Opens a video file and starts its decoding worker.
LOOPWALL_API int32_t LOOPWALL_CALL
LoopWallEngine_Open(
    LoopWallEngineHandle* engine,
    const wchar_t* filePath,
    LoopWallFrameCallback frameCallback,
    LoopWallErrorCallback errorCallback,
    void* userData
);


// Starts playback.
LOOPWALL_API int32_t LOOPWALL_CALL
LoopWallEngine_Play(
    LoopWallEngineHandle* engine
);


// Pauses playback.
LOOPWALL_API int32_t LOOPWALL_CALL
LoopWallEngine_Pause(
    LoopWallEngineHandle* engine
);


// Stops playback.
LOOPWALL_API int32_t LOOPWALL_CALL
LoopWallEngine_Stop(
    LoopWallEngineHandle* engine
);


// Enables or disables continuous looping.
LOOPWALL_API int32_t LOOPWALL_CALL
LoopWallEngine_SetLooping(
    LoopWallEngineHandle* engine,
    int32_t enabled
);


// Creates and releases the optional Direct3D 11 wallpaper renderer.
LOOPWALL_API int32_t LOOPWALL_CALL
LoopWallD3DRenderer_Create(LoopWallD3DRenderer** renderer);

LOOPWALL_API void LOOPWALL_CALL
LoopWallD3DRenderer_Destroy(LoopWallD3DRenderer* renderer);

LOOPWALL_API int32_t LOOPWALL_CALL
LoopWallD3DRenderer_AttachWindow(
    LoopWallD3DRenderer* renderer,
    void* windowHandle,
    uint32_t width,
    uint32_t height
);

LOOPWALL_API int32_t LOOPWALL_CALL
LoopWallD3DRenderer_ResizeWindow(
    LoopWallD3DRenderer* renderer,
    void* windowHandle,
    uint32_t width,
    uint32_t height
);

LOOPWALL_API int32_t LOOPWALL_CALL
LoopWallD3DRenderer_RenderFrame(
    LoopWallD3DRenderer* renderer,
    const uint8_t* pixels,
    uint32_t width,
    uint32_t height,
    uint32_t stride
);


#ifdef __cplusplus
}
#endif
