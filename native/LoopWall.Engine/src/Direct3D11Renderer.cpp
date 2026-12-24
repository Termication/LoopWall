#include "Direct3D11Renderer.h"

#include <windows.h>
#include <d3d11.h>
#include <d3dcompiler.h>
#include <dxgi.h>
#include <wrl/client.h>

#include <algorithm>
#include <cstring>
#include <mutex>
#include <new>
#include <vector>

using Microsoft::WRL::ComPtr;

namespace LoopWall
{
namespace
{
    struct Vertex
    {
        float position[3];
        float uv[2];
    };

    struct ShaderConstants
    {
        float uvRect[4];
    };

    struct Surface
    {
        HWND window = nullptr;
        uint32_t width = 0;
        uint32_t height = 0;
        ComPtr<IDXGISwapChain> swapChain;
        ComPtr<ID3D11RenderTargetView> renderTarget;
    };

    constexpr Vertex kQuad[] =
    {
        {{-1.0f,  1.0f, 0.0f}, {0.0f, 0.0f}},
        {{ 1.0f,  1.0f, 0.0f}, {1.0f, 0.0f}},
        {{ 1.0f, -1.0f, 0.0f}, {1.0f, 1.0f}},
        {{-1.0f,  1.0f, 0.0f}, {0.0f, 0.0f}},
        {{ 1.0f, -1.0f, 0.0f}, {1.0f, 1.0f}},
        {{-1.0f, -1.0f, 0.0f}, {0.0f, 1.0f}}
    };

    constexpr char kVertexShader[] = R"(
struct VSInput
{
    float3 position : POSITION;
    float2 uv : TEXCOORD0;
};

struct VSOutput
{
    float4 position : SV_POSITION;
    float2 uv : TEXCOORD0;
};

VSOutput main(VSInput input)
{
    VSOutput output;
    output.position = float4(input.position, 1.0f);
    output.uv = input.uv;
    return output;
}
)";

    constexpr char kPixelShader[] = R"(
Texture2D frameTexture : register(t0);
SamplerState frameSampler : register(s0);

cbuffer FrameConstants : register(b0)
{
    float4 uvRect;
};

float4 main(float4 position : SV_POSITION, float2 uv : TEXCOORD0) : SV_TARGET
{
    float2 mappedUv = lerp(uvRect.xy, uvRect.zw, uv);
    return frameTexture.Sample(frameSampler, mappedUv);
}
)";

    HRESULT CompileShader(const char* source, const char* target, ComPtr<ID3DBlob>& result)
    {
        ComPtr<ID3DBlob> errors;
        const HRESULT hr = D3DCompile(
            source,
            std::strlen(source),
            nullptr,
            nullptr,
            nullptr,
            "main",
            target,
            D3DCOMPILE_ENABLE_STRICTNESS,
            0,
            &result,
            &errors);
        return hr;
    }
}

class Direct3D11Renderer
{
public:
    HRESULT AttachWindow(HWND window, uint32_t width, uint32_t height)
    {
        if (window == nullptr || width == 0 || height == 0)
            return E_INVALIDARG;

        std::lock_guard lock(m_mutex);
        for (auto& surface : m_surfaces)
        {
            if (surface.window == window)
                return ResizeSurface(surface, width, height);
        }

        Surface surface;
        surface.window = window;
        surface.width = width;
        surface.height = height;

        HRESULT result = EnsureDevice(surface);
        if (FAILED(result))
            return result;

        result = CreateRenderTarget(surface);
        if (FAILED(result))
            return result;

        m_surfaces.push_back(std::move(surface));
        return S_OK;
    }

    HRESULT ResizeWindow(HWND window, uint32_t width, uint32_t height)
    {
        if (window == nullptr || width == 0 || height == 0)
            return E_INVALIDARG;

        std::lock_guard lock(m_mutex);
        for (auto& surface : m_surfaces)
        {
            if (surface.window == window)
                return ResizeSurface(surface, width, height);
        }

        return HRESULT_FROM_WIN32(ERROR_NOT_FOUND);
    }

    HRESULT RenderFrame(const uint8_t* pixels, uint32_t width, uint32_t height, uint32_t stride)
    {
        if (pixels == nullptr || width == 0 || height == 0 || stride < width * 4)
            return E_INVALIDARG;

        std::lock_guard lock(m_mutex);
        if (m_surfaces.empty() || m_device == nullptr || m_context == nullptr)
            return MF_E_NOT_INITIALIZED;

        HRESULT result = EnsureFrameTexture(width, height);
        if (FAILED(result))
            return result;

        D3D11_MAPPED_SUBRESOURCE mapped{};
        result = m_context->Map(m_frameTexture.Get(), 0, D3D11_MAP_WRITE_DISCARD, 0, &mapped);
        if (FAILED(result))
            return result;

        for (uint32_t row = 0; row < height; ++row)
        {
            auto* destination = static_cast<uint8_t*>(mapped.pData) + row * mapped.RowPitch;
            const auto* source = pixels + row * stride;
            std::memcpy(destination, source, width * 4);
        }
        m_context->Unmap(m_frameTexture.Get(), 0);

        for (auto& surface : m_surfaces)
        {
            result = DrawSurface(surface, width, height);
            if (FAILED(result))
                return result;
        }

        return S_OK;
    }

private:
    HRESULT EnsureDevice(Surface& surface)
    {
        if (m_device != nullptr)
            return CreateSwapChain(surface);

        DXGI_SWAP_CHAIN_DESC description{};
        description.BufferCount = 2;
        description.BufferDesc.Width = surface.width;
        description.BufferDesc.Height = surface.height;
        description.BufferDesc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        description.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
        description.OutputWindow = surface.window;
        description.SampleDesc.Count = 1;
        description.Windowed = TRUE;
        description.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;

        const D3D_FEATURE_LEVEL featureLevels[] =
        {
            D3D_FEATURE_LEVEL_11_1,
            D3D_FEATURE_LEVEL_11_0,
            D3D_FEATURE_LEVEL_10_1
        };
        D3D_FEATURE_LEVEL selectedLevel{};
        ComPtr<ID3D11Device> device;
        ComPtr<ID3D11DeviceContext> context;
        HRESULT result = D3D11CreateDeviceAndSwapChain(
            nullptr,
            D3D_DRIVER_TYPE_HARDWARE,
            nullptr,
            0,
            featureLevels,
            ARRAYSIZE(featureLevels),
            D3D11_SDK_VERSION,
            &description,
            &surface.swapChain,
            &device,
            &selectedLevel,
            &context);
        if (FAILED(result))
            return result;

        m_device = std::move(device);
        m_context = std::move(context);

        ComPtr<IDXGIDevice> dxgiDevice;
        result = m_device.As(&dxgiDevice);
        if (FAILED(result))
            return result;

        ComPtr<IDXGIAdapter> adapter;
        result = dxgiDevice->GetAdapter(&adapter);
        if (FAILED(result))
            return result;

        result = adapter->GetParent(IID_PPV_ARGS(&m_factory));
        if (FAILED(result))
            return result;

        return CreateSharedResources();
    }

    HRESULT CreateSwapChain(Surface& surface)
    {
        DXGI_SWAP_CHAIN_DESC description{};
        description.BufferCount = 2;
        description.BufferDesc.Width = surface.width;
        description.BufferDesc.Height = surface.height;
        description.BufferDesc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        description.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
        description.OutputWindow = surface.window;
        description.SampleDesc.Count = 1;
        description.Windowed = TRUE;
        description.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
        return m_factory->CreateSwapChain(m_device.Get(), &description, &surface.swapChain);
    }

    HRESULT CreateSharedResources()
    {
        ComPtr<ID3DBlob> vertexBytecode;
        HRESULT result = CompileShader(kVertexShader, "vs_4_0", vertexBytecode);
        if (FAILED(result))
            return result;

        ComPtr<ID3DBlob> pixelBytecode;
        result = CompileShader(kPixelShader, "ps_4_0", pixelBytecode);
        if (FAILED(result))
            return result;

        result = m_device->CreateVertexShader(
            vertexBytecode->GetBufferPointer(),
            vertexBytecode->GetBufferSize(),
            nullptr,
            &m_vertexShader);
        if (FAILED(result))
            return result;

        result = m_device->CreatePixelShader(
            pixelBytecode->GetBufferPointer(),
            pixelBytecode->GetBufferSize(),
            nullptr,
            &m_pixelShader);
        if (FAILED(result))
            return result;

        const D3D11_INPUT_ELEMENT_DESC inputLayout[] =
        {
            {"POSITION", 0, DXGI_FORMAT_R32G32B32_FLOAT, 0, 0, D3D11_INPUT_PER_VERTEX_DATA, 0},
            {"TEXCOORD", 0, DXGI_FORMAT_R32G32_FLOAT, 0, 12, D3D11_INPUT_PER_VERTEX_DATA, 0}
        };
        result = m_device->CreateInputLayout(
            inputLayout,
            ARRAYSIZE(inputLayout),
            vertexBytecode->GetBufferPointer(),
            vertexBytecode->GetBufferSize(),
            &m_inputLayout);
        if (FAILED(result))
            return result;

        D3D11_BUFFER_DESC vertexDescription{};
        vertexDescription.ByteWidth = sizeof(kQuad);
        vertexDescription.Usage = D3D11_USAGE_IMMUTABLE;
        vertexDescription.BindFlags = D3D11_BIND_VERTEX_BUFFER;
        D3D11_SUBRESOURCE_DATA vertexData{};
        vertexData.pSysMem = kQuad;
        result = m_device->CreateBuffer(&vertexDescription, &vertexData, &m_vertexBuffer);
        if (FAILED(result))
            return result;

        D3D11_BUFFER_DESC constantDescription{};
        constantDescription.ByteWidth = sizeof(ShaderConstants);
        constantDescription.Usage = D3D11_USAGE_DEFAULT;
        constantDescription.BindFlags = D3D11_BIND_CONSTANT_BUFFER;
        result = m_device->CreateBuffer(&constantDescription, nullptr, &m_constants);
        if (FAILED(result))
            return result;

        D3D11_SAMPLER_DESC samplerDescription{};
        samplerDescription.Filter = D3D11_FILTER_MIN_MAG_MIP_LINEAR;
        samplerDescription.AddressU = D3D11_TEXTURE_ADDRESS_CLAMP;
        samplerDescription.AddressV = D3D11_TEXTURE_ADDRESS_CLAMP;
        samplerDescription.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
        samplerDescription.MaxLOD = D3D11_FLOAT32_MAX;
        result = m_device->CreateSamplerState(&samplerDescription, &m_sampler);
        if (FAILED(result))
            return result;

        return S_OK;
    }

    HRESULT EnsureFrameTexture(uint32_t width, uint32_t height)
    {
        if (m_frameTexture != nullptr && m_frameWidth == width && m_frameHeight == height)
            return S_OK;

        m_frameTexture.Reset();
        m_frameView.Reset();

        D3D11_TEXTURE2D_DESC description{};
        description.Width = width;
        description.Height = height;
        description.MipLevels = 1;
        description.ArraySize = 1;
        description.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        description.SampleDesc.Count = 1;
        description.Usage = D3D11_USAGE_DYNAMIC;
        description.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        description.CPUAccessFlags = D3D11_CPU_ACCESS_WRITE;
        HRESULT result = m_device->CreateTexture2D(&description, nullptr, &m_frameTexture);
        if (FAILED(result))
            return result;

        result = m_device->CreateShaderResourceView(m_frameTexture.Get(), nullptr, &m_frameView);
        if (FAILED(result))
            return result;

        m_frameWidth = width;
        m_frameHeight = height;
        return S_OK;
    }

    HRESULT CreateRenderTarget(Surface& surface)
    {
        ComPtr<ID3D11Texture2D> backBuffer;
        HRESULT result = surface.swapChain->GetBuffer(0, IID_PPV_ARGS(&backBuffer));
        if (FAILED(result))
            return result;

        return m_device->CreateRenderTargetView(backBuffer.Get(), nullptr, &surface.renderTarget);
    }

    HRESULT ResizeSurface(Surface& surface, uint32_t width, uint32_t height)
    {
        if (surface.width == width && surface.height == height)
            return S_OK;

        surface.renderTarget.Reset();
        HRESULT result = surface.swapChain->ResizeBuffers(0, width, height, DXGI_FORMAT_UNKNOWN, 0);
        if (FAILED(result))
            return result;

        surface.width = width;
        surface.height = height;
        return CreateRenderTarget(surface);
    }

    HRESULT DrawSurface(Surface& surface, uint32_t frameWidth, uint32_t frameHeight)
    {
        const double frameAspect = static_cast<double>(frameWidth) / frameHeight;
        const double surfaceAspect = static_cast<double>(surface.width) / surface.height;
        float left = 0.0f;
        float top = 0.0f;
        float right = 1.0f;
        float bottom = 1.0f;
        if (frameAspect > surfaceAspect)
        {
            const float visibleWidth = static_cast<float>(surfaceAspect / frameAspect);
            left = (1.0f - visibleWidth) * 0.5f;
            right = left + visibleWidth;
        }
        else if (frameAspect < surfaceAspect)
        {
            const float visibleHeight = static_cast<float>(frameAspect / surfaceAspect);
            top = (1.0f - visibleHeight) * 0.5f;
            bottom = top + visibleHeight;
        }

        const ShaderConstants constants{{left, top, right, bottom}};
        m_context->UpdateSubresource(m_constants.Get(), 0, nullptr, &constants, 0, 0);

        ID3D11RenderTargetView* target = surface.renderTarget.Get();
        m_context->OMSetRenderTargets(1, &target, nullptr);
        const float clearColor[] = {0.0f, 0.0f, 0.0f, 1.0f};
        m_context->ClearRenderTargetView(target, clearColor);

        D3D11_VIEWPORT viewport{};
        viewport.Width = static_cast<float>(surface.width);
        viewport.Height = static_cast<float>(surface.height);
        viewport.MaxDepth = 1.0f;
        m_context->RSSetViewports(1, &viewport);

        const UINT stride = sizeof(Vertex);
        const UINT offset = 0;
        ID3D11Buffer* vertexBuffer = m_vertexBuffer.Get();
        m_context->IASetVertexBuffers(0, 1, &vertexBuffer, &stride, &offset);
        m_context->IASetInputLayout(m_inputLayout.Get());
        m_context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        m_context->VSSetShader(m_vertexShader.Get(), nullptr, 0);
        m_context->PSSetShader(m_pixelShader.Get(), nullptr, 0);
        ID3D11Buffer* constantsBuffer = m_constants.Get();
        m_context->PSSetConstantBuffers(0, 1, &constantsBuffer);
        ID3D11ShaderResourceView* frameView = m_frameView.Get();
        m_context->PSSetShaderResources(0, 1, &frameView);
        ID3D11SamplerState* sampler = m_sampler.Get();
        m_context->PSSetSamplers(0, 1, &sampler);
        m_context->Draw(ARRAYSIZE(kQuad), 0);

        return surface.swapChain->Present(1, 0);
    }

    std::mutex m_mutex;
    ComPtr<ID3D11Device> m_device;
    ComPtr<ID3D11DeviceContext> m_context;
    ComPtr<IDXGIFactory> m_factory;
    ComPtr<ID3D11VertexShader> m_vertexShader;
    ComPtr<ID3D11PixelShader> m_pixelShader;
    ComPtr<ID3D11InputLayout> m_inputLayout;
    ComPtr<ID3D11Buffer> m_vertexBuffer;
    ComPtr<ID3D11Buffer> m_constants;
    ComPtr<ID3D11SamplerState> m_sampler;
    ComPtr<ID3D11Texture2D> m_frameTexture;
    ComPtr<ID3D11ShaderResourceView> m_frameView;
    uint32_t m_frameWidth = 0;
    uint32_t m_frameHeight = 0;
    std::vector<Surface> m_surfaces;
};
}

extern "C"
{
    int32_t __cdecl LoopWallD3DRenderer_Create(LoopWallD3DRenderer** renderer)
    {
        if (renderer == nullptr)
            return static_cast<int32_t>(E_POINTER);

        *renderer = nullptr;
        try
        {
            auto handle = std::make_unique<LoopWallD3DRenderer>();
            handle->implementation = std::make_unique<LoopWall::Direct3D11Renderer>();
            *renderer = handle.release();
            return static_cast<int32_t>(S_OK);
        }
        catch (const std::bad_alloc&)
        {
            return static_cast<int32_t>(E_OUTOFMEMORY);
        }
        catch (...)
        {
            return static_cast<int32_t>(E_FAIL);
        }
    }

    void __cdecl LoopWallD3DRenderer_Destroy(LoopWallD3DRenderer* renderer)
    {
        delete renderer;
    }

    int32_t __cdecl LoopWallD3DRenderer_AttachWindow(
        LoopWallD3DRenderer* renderer,
        void* windowHandle,
        uint32_t width,
        uint32_t height)
    {
        if (renderer == nullptr || renderer->implementation == nullptr)
            return static_cast<int32_t>(E_POINTER);

        try
        {
            return static_cast<int32_t>(renderer->implementation->AttachWindow(
                static_cast<HWND>(windowHandle), width, height));
        }
        catch (...)
        {
            return static_cast<int32_t>(E_FAIL);
        }
    }

    int32_t __cdecl LoopWallD3DRenderer_ResizeWindow(
        LoopWallD3DRenderer* renderer,
        void* windowHandle,
        uint32_t width,
        uint32_t height)
    {
        if (renderer == nullptr || renderer->implementation == nullptr)
            return static_cast<int32_t>(E_POINTER);

        try
        {
            return static_cast<int32_t>(renderer->implementation->ResizeWindow(
                static_cast<HWND>(windowHandle), width, height));
        }
        catch (...)
        {
            return static_cast<int32_t>(E_FAIL);
        }
    }

    int32_t __cdecl LoopWallD3DRenderer_RenderFrame(
        LoopWallD3DRenderer* renderer,
        const uint8_t* pixels,
        uint32_t width,
        uint32_t height,
        uint32_t stride)
    {
        if (renderer == nullptr || renderer->implementation == nullptr)
            return static_cast<int32_t>(E_POINTER);

        try
        {
            return static_cast<int32_t>(renderer->implementation->RenderFrame(
                pixels, width, height, stride));
        }
        catch (...)
        {
            return static_cast<int32_t>(E_FAIL);
        }
    }
}
}
