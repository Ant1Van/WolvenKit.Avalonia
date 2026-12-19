#include <cstdint>
#include <cstring>
#include <sstream>
#include <string>

#include "revorb/revorb.hpp"
#include "ww2ogg/ww2ogg.h"

#if defined(_WIN32)
#define WK_WWTOOLS_EXPORT __declspec(dllexport)
#else
#define WK_WWTOOLS_EXPORT __attribute__((visibility("default")))
#endif

namespace {

constexpr uint64_t kMaxWemInputBytes = 256ULL * 1024 * 1024;

struct ThreadConversionCache {
    std::string input;
    std::string output;

    void clear() noexcept {
        input.clear();
        output.clear();
        input.shrink_to_fit();
        output.shrink_to_fit();
    }
};

thread_local ThreadConversionCache g_cache;

bool ConvertWemToOgg(const uint8_t* inData, uint64_t inSize, std::string& outOgg) {
    if (!inData || inSize == 0 || inSize > kMaxWemInputBytes) {
        return false;
    }

    try {
        std::string wemInput(reinterpret_cast<const char*>(inData), static_cast<size_t>(inSize));
        std::stringstream oggStream;
        if (!ww2ogg::ww2ogg(wemInput, oggStream)) {
            return false;
        }

        std::stringstream revorbStream;
        if (!revorb::revorb(oggStream, revorbStream)) {
            return false;
        }

        outOgg = revorbStream.str();
        return !outOgg.empty();
    } catch (...) {
        outOgg.clear();
        return false;
    }
}

} // namespace

extern "C" WK_WWTOOLS_EXPORT uint64_t get_wem_to_ogg_size(const uint8_t* inData, uint64_t inSize) {
    g_cache.clear();

    std::string ogg;
    if (!ConvertWemToOgg(inData, inSize, ogg)) {
        return 0;
    }

    try {
        g_cache.input.assign(reinterpret_cast<const char*>(inData), static_cast<size_t>(inSize));
        g_cache.output = std::move(ogg);
        return static_cast<uint64_t>(g_cache.output.size());
    } catch (...) {
        g_cache.clear();
        return 0;
    }
}

extern "C" WK_WWTOOLS_EXPORT void wem_to_ogg(const uint8_t* inData, uint64_t inSize, uint8_t* outData) {
    if (!inData || !outData || inSize == 0 || inSize > kMaxWemInputBytes) {
        g_cache.clear();
        return;
    }

    if (g_cache.input.size() == static_cast<size_t>(inSize) &&
        !g_cache.output.empty() &&
        std::memcmp(g_cache.input.data(), inData, static_cast<size_t>(inSize)) == 0) {
        std::memcpy(outData, g_cache.output.data(), g_cache.output.size());
        g_cache.clear();
        return;
    }

    g_cache.clear();
    std::string ogg;
    if (ConvertWemToOgg(inData, inSize, ogg)) {
        std::memcpy(outData, ogg.data(), ogg.size());
    }
}
