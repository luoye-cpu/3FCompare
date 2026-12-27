// P7 FEL module-path composition probe.
//
// Why this exists: the fixed-frame probe (ct_inject_pixel_probe) seeks to the
// requested frame inside every arm. On a dual-layer P7 file the base-layer
// packet for the target arrives before its paired EL batch, so that seek lands
// on the target picture before the EL is queued and the renderer correctly
// withholds the kind-3 table for that one frame. That makes a working EL
// composition path look like "A == B". This probe never seeks: it plays from
// the start, pauses at a sequence of frame ordinals and records the PTS with
// the sampled band. Run it once without a module (baseline) and once with the
// module's injection pump active, then compare the two dumps by framePts.
//
// usage: ct_fel_module_probe <media> [--module <dll> --code <code>]
//        [--backend d3d12|d3d11] [--decode gpu|cpu] [--steps 6]
//        [--color sdr|hdr] [--dump <dir>]
//
// Without --module it runs the baseline arm (no pump).

#include <windows.h>

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <string>
#include <thread>
#include <vector>

#include "3FP/Api/FFF.Player.Api.h"

namespace {

bool g_open = false;
void __cdecl OnEvent(void*, const FFF3FPEvent type, const char*) {
    if (type == FFF3FPEvent::OpenCompleted) g_open = true;
}

void Pump(const int milliseconds) {
    const auto deadline = std::chrono::steady_clock::now() + std::chrono::milliseconds(milliseconds);
    MSG message;
    while (std::chrono::steady_clock::now() < deadline) {
        while (PeekMessageW(&message, nullptr, 0, 0, PM_REMOVE)) {
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(4));
    }
}

struct Band {
    std::vector<float> raw;
    bool ok = false;
};

Band ReadBand(FFF3FPHandle player, const std::uint32_t y, const std::uint32_t height,
    const std::uint32_t width) {
    Band band;
    band.raw.assign(static_cast<std::size_t>(width) * height * 4u, 0.0f);
    std::uint32_t bits = 0;
    if (FFF3FP_ReadVideoPixelRegion(player, 0, y, width, height, band.raw.data(),
            static_cast<std::uint32_t>(band.raw.size()), &bits) != FFFResult::Success)
        return band;
    band.ok = true;
    return band;
}

std::uint32_t ResolveBandWidth(FFF3FPHandle player) {
    for (const std::uint32_t candidate : {1600u, 1280u, 1024u})
        if (ReadBand(player, 8u, 8u, candidate).ok) return candidate;
    return 0;
}

bool Identical(const Band& a, const Band& b) {
    return a.ok && b.ok && a.raw.size() == b.raw.size() &&
        std::memcmp(a.raw.data(), b.raw.data(), a.raw.size() * sizeof(float)) == 0;
}

std::uint32_t Fingerprint(const Band& band) {
    if (!band.ok) return 0;
    std::uint32_t hash = 2166136261u;
    const auto* bytes = reinterpret_cast<const std::uint8_t*>(band.raw.data());
    for (std::size_t i = 0; i < band.raw.size() * sizeof(float); ++i)
        hash = (hash ^ bytes[i]) * 16777619u;
    return hash;
}

struct Diag {
    std::uint64_t applied = 0, refused = 0;
};
Diag ReadDiag(FFF3FPHandle player) {
    FFF3FPHdrSignalDiagnostics diagnostics{};
    diagnostics.size = sizeof(diagnostics);
    diagnostics.version = 20;
    Diag out{};
    if (FFF3FP_GetHdrSignalDiagnostics(player, &diagnostics) != FFFResult::Success) return out;
    out.applied = diagnostics.dynamicCurveFramesApplied;
    out.refused = diagnostics.dynamicCurveFramesRefused;
    return out;
}

struct MirrorInjectionApi {
    std::uint32_t size;
    std::uint32_t version;
    int(__cdecl* start)(void* kernelHandle);
    void(__cdecl* stop)();
    void(__cdecl* readStatus)(void* status);
};
struct MirrorInjectionStatus {
    std::uint32_t size;
    std::uint32_t running;
    std::uint64_t framesInjected;
    std::uint64_t framesUnchanged;
    std::uint64_t framesSkipped;
    std::uint64_t framesNoMetadata;
    std::int64_t lastFrameIndex;
    float lastFramePeakNits;
    char contentText[64];
    char compositionText[64];
};

}  // namespace

int wmain(int argc, wchar_t** argv) {
    if (argc < 2) {
        std::printf("usage: ct_fel_module_probe <media> [--module <dll> --code <code>] "
                    "[--backend d3d12|d3d11] [--decode gpu|cpu] [--steps 6] [--dump <dir>]\n");
        return 2;
    }
    const std::wstring media = argv[1];
    std::wstring modulePath, dumpDir, authCodeW;
    bool moduleMode = false;
    bool hardware = true;
    std::uint32_t backend = 1u;  // default d3d12
    int steps = 6;
    FFF3FPColorMode colorMode = FFF3FPColorMode::MapToSdr;
    for (int i = 2; i < argc; ++i) {
        const std::wstring arg = argv[i];
        if (arg == L"--module" && i + 1 < argc) { modulePath = argv[++i]; moduleMode = true; }
        else if (arg == L"--code" && i + 1 < argc) authCodeW = argv[++i];
        else if (arg == L"--backend" && i + 1 < argc)
            backend = std::wcscmp(argv[++i], L"d3d11") == 0 ? 0u : 1u;
        else if (arg == L"--decode" && i + 1 < argc)
            hardware = std::wcscmp(argv[++i], L"cpu") != 0;
        else if (arg == L"--steps" && i + 1 < argc) steps = _wtoi(argv[++i]);
        else if (arg == L"--color" && i + 1 < argc)
            colorMode = std::wcscmp(argv[++i], L"hdr") == 0 ? FFF3FPColorMode::MapToHdr
                                                           : FFF3FPColorMode::MapToSdr;
        else if (arg == L"--dump" && i + 1 < argc) dumpDir = argv[++i];
    }
    if (steps < 1) steps = 1;

    HMODULE module = nullptr;
    int(__cdecl* injectionStart)(void*) = nullptr;
    void(__cdecl* injectionStop)() = nullptr;
    void(__cdecl* injectionReadStatus)(void*) = nullptr;

    if (moduleMode) {
        module = ::LoadLibraryExW(modulePath.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
        if (module == nullptr) { std::printf("LoadLibrary failed err=%lu\n", GetLastError()); return 3; }
        std::string authCode;
        if (!authCodeW.empty()) {
            const int size = WideCharToMultiByte(CP_UTF8, 0, authCodeW.c_str(), -1, nullptr, 0, nullptr, nullptr);
            if (size > 1) {
                authCode.resize(static_cast<std::size_t>(size - 1));
                WideCharToMultiByte(CP_UTF8, 0, authCodeW.c_str(), -1, authCode.data(), size, nullptr, nullptr);
            }
            const auto authenticate = reinterpret_cast<int(__cdecl*)(const char*)>(
                ::GetProcAddress(module, "FFF_ColorTransformAuthenticate"));
            if (authenticate == nullptr) { std::printf("no authenticate export\n"); return 3; }
            const int accepted = authenticate(authCode.c_str());
            std::printf("authenticate=%d\n", accepted);
        }
        const auto getInjection = reinterpret_cast<int(__cdecl*)(std::uint32_t, MirrorInjectionApi*)>(
            ::GetProcAddress(module, "FFF_GetInjectionApi"));
        MirrorInjectionApi injection{};
        injection.size = sizeof(injection);
        if (getInjection == nullptr || getInjection(1u, &injection) != 0) {
            std::printf("injection api unavailable\n");
            return 3;
        }
        injectionStart = injection.start;
        injectionStop = injection.stop;
        injectionReadStatus = injection.readStatus;
    }

    WNDCLASSW wc{};
    wc.lpfnWndProc = DefWindowProcW;
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.lpszClassName = L"CtFelModuleProbeWnd";
    RegisterClassW(&wc);
    const HWND window = CreateWindowExW(0, L"CtFelModuleProbeWnd", L"ct-fel-module",
        WS_OVERLAPPEDWINDOW, 20, 20, 1616, 900, nullptr, nullptr, wc.hInstance, nullptr);

    FFF3FPConfiguration configuration{};
    configuration.size = sizeof(configuration);
    configuration.version = FFF3FP_GetApiVersion();
    configuration.outputWindow = window;
    configuration.decodeMode = hardware ? FFF3FPDecodeMode::D3D11 : FFF3FPDecodeMode::Cpu;
    configuration.colorMode = colorMode;
    configuration.sdrScRgbMode = 1;
    configuration.sdrPeakNits = 100.0f;
    configuration.sdrPaperWhiteNits = 203.0f;
    configuration.eventCallback = &OnEvent;
    configuration.preferredAdapterIndex = -1;

    FFF3FPHandle player = nullptr;
    if (FFF3FP_Create(&configuration, &player) != FFFResult::Success || player == nullptr) {
        std::printf("Create failed\n"); return 4;
    }
    FFF3FP_SetVideoRenderBackend(player, backend);
    const auto mediaUtf8 = std::filesystem::path(media).u8string();
    if (FFF3FP_Open(player, reinterpret_cast<const char*>(mediaUtf8.c_str())) != FFFResult::Success) {
        std::printf("Open failed\n");
        FFF3FP_Destroy(player);
        return 4;
    }
    for (int i = 0; i < 300 && !g_open; ++i) Pump(50);

    // Real-host timing for the module arm: start the pump as soon as Open
    // returns, before the first Play. The pump's requestAuxiliaryMetadata is
    // what arms the second HEVC stream; starting it after playback would lose
    // the leading EL packets.
    if (moduleMode) {
        const int started = injectionStart(player);
        std::printf("injection.start=%d\n", started);
        if (started != 0) { FFF3FP_Destroy(player); return 5; }
    }

    FFF3FP_Play(player);
    Pump(700);
    const auto bandWidth = ResolveBandWidth(player);
    if (bandWidth == 0) { std::printf("pixel readback failed\n"); return 6; }
    FFF3FP_Pause(player);
    Pump(300);

    std::filesystem::path outDir = dumpDir;
    if (!outDir.empty()) std::filesystem::create_directories(outDir);
    constexpr std::uint32_t targetY = 300u, stripHeight = 48u;

    const auto sampleStable = [&](Band& band) {
        Band first = ReadBand(player, targetY, stripHeight, bandWidth);
        Pump(300);
        Band second = ReadBand(player, targetY, stripHeight, bandWidth);
        if (!Identical(first, second)) return false;
        band = first;
        return band.ok;
    };
    const auto playUntil = [&](const std::int64_t target) {
        FFF3FP_Play(player);
        FFF3FPSnapshot snapshot{};
        snapshot.size = sizeof(snapshot);
        snapshot.version = 21;
        for (int waited = 0; waited < 5000; waited += 4) {
            Pump(4);
            (void)FFF3FP_GetSnapshot(player, &snapshot);
            if (snapshot.frameIndex >= target) break;
        }
        FFF3FP_Pause(player);
        Pump(450);
        (void)FFF3FP_GetSnapshot(player, &snapshot);
        return snapshot;
    };

    std::printf("== %s backend=%u decode=%s\n",
        moduleMode ? "module" : "baseline", backend, hardware ? "gpu" : "cpu");
    int written = 0;
    for (std::int64_t base = 24; base <= 24 * steps; base += 24) {
        for (std::int64_t target = base; target <= base + 1; ++target) {
            const auto snapshot = playUntil(target);
            Band band;
            const bool stable = sampleStable(band);
            std::printf("  target=%lld frame=%lld pts=%lld pos=%lld drop=%llu crc=%08X stable=%d\n",
                static_cast<long long>(target), static_cast<long long>(snapshot.frameIndex),
                static_cast<long long>(snapshot.framePts),
                static_cast<long long>(snapshot.position100ns),
                static_cast<unsigned long long>(snapshot.droppedVideoFrames),
                Fingerprint(band), stable ? 1 : 0);
            if (stable && band.ok && !outDir.empty()) {
                std::ofstream out(outDir / ("band_p" + std::to_string(snapshot.framePts) + ".f32"),
                    std::ios::binary);
                out.write(reinterpret_cast<const char*>(band.raw.data()),
                    static_cast<std::streamsize>(band.raw.size() * sizeof(float)));
                ++written;
            }
            std::fflush(stdout);
        }
    }

    const auto diag = ReadDiag(player);
    if (moduleMode) {
        MirrorInjectionStatus status{};
        status.size = sizeof(status);
        injectionReadStatus(&status);
        std::printf("status: running=%u injected=%llu unchanged=%llu skipped=%llu noMeta=%llu "
                    "lastFrame=%lld content=\"%s\" composition=\"%s\"\n",
            status.running,
            static_cast<unsigned long long>(status.framesInjected),
            static_cast<unsigned long long>(status.framesUnchanged),
            static_cast<unsigned long long>(status.framesSkipped),
            static_cast<unsigned long long>(status.framesNoMetadata),
            static_cast<long long>(status.lastFrameIndex),
            status.contentText, status.compositionText);
        injectionStop();
    }
    std::printf("backend: requested=%u actual=%u applied=%llu refused=%llu samples=%d\n",
        backend, 1u, static_cast<unsigned long long>(diag.applied),
        static_cast<unsigned long long>(diag.refused), written);

    FFF3FP_Close(player);
    FFF3FP_Destroy(player);
    if (module != nullptr) ::FreeLibrary(module);
    return 0;
}
