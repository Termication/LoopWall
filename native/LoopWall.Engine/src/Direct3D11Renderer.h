#pragma once

#include "LoopWallEngine.h"

#include <cstdint>
#include <memory>

namespace LoopWall
{
class Direct3D11Renderer;
}

struct LoopWallD3DRenderer
{
    std::unique_ptr<LoopWall::Direct3D11Renderer> implementation;
};

extern "C"
{
    LOOPWALL_API int32_t LOOPWALL_CALL LoopWallD3DRenderer_Create(LoopWallD3DRenderer** renderer);
    LOOPWALL_API void LOOPWALL_CALL LoopWallD3DRenderer_Destroy(LoopWallD3DRenderer* renderer);
    LOOPWALL_API int32_t LOOPWALL_CALL LoopWallD3DRenderer_AttachWindow(
        LoopWallD3DRenderer* renderer,
        void* windowHandle,
        uint32_t width,
        uint32_t height);
    LOOPWALL_API int32_t LOOPWALL_CALL LoopWallD3DRenderer_ResizeWindow(
        LoopWallD3DRenderer* renderer,
        void* windowHandle,
        uint32_t width,
        uint32_t height);
    LOOPWALL_API int32_t LOOPWALL_CALL LoopWallD3DRenderer_RenderFrame(
        LoopWallD3DRenderer* renderer,
        const uint8_t* pixels,
        uint32_t width,
        uint32_t height,
        uint32_t stride);
}
