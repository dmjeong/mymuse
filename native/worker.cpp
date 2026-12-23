#include "inspection.hpp"
#include <cstdio>
#include <fcntl.h>
#include <io.h>
#include <string_view>

// Binary stdin/stdout only. No input paths, plugins, shell or generated code.
static void readBytes(void* data, size_t size) {
    if (std::fread(data, 1, size, stdin) != size) throw std::runtime_error("Input closed");
}
static void writeBytes(const void* data, size_t size) {
    if (size && std::fwrite(data, 1, size, stdout) != size) throw std::runtime_error("Output closed");
}
static void send(int value) { writeBytes(&value, sizeof(value)); }

int main(int argc, char** argv) try {
    static_assert(sizeof(int) == 4 && sizeof(mymuse::Region) == 20);
    static_assert(std::string_view(CV_VERSION) == "5.0.0", "Rebuild with OpenCV 5.0.0");
    if (argc == 2 && std::string_view(argv[1]) == "--version") {
        std::puts(cv::getVersionString().c_str());
        return 0;
    }
    if (argc != 1 || cv::getVersionString() != CV_VERSION) return 2;
    _setmode(_fileno(stdin), _O_BINARY);
    _setmode(_fileno(stdout), _O_BINARY);
    cv::setNumThreads(1);
    int h[4];
    readBytes(h, sizeof(h));
    if (h[0] != 0x4d4d4901 || h[1] <= 0 || h[2] <= 0 || h[1] > 20000 ||
        h[2] > 20000 || h[1] * h[2] > 25000000 || (h[3] != 0 && h[3] != 1)) return 2;
    auto frame = [&]() {
        cv::Mat input(h[2], h[1], CV_8UC4);
        readBytes(input.data, input.total() * 4);
        return mymuse::gray(input);
    };
    const auto src = frame();
    const auto reference = h[3] ? frame() : cv::Mat{};
    cv::Mat signal;
    int mode = -1, radius = -1;
    int p[7];
    while (std::fread(p, sizeof(p), 1, stdin) == 1) {
        mymuse::Recipe recipe{mymuse::Mode(p[0]), p[1], p[2], p[3], p[4], p[5], p[6]};
        mymuse::validate(recipe);
        if (mode != p[0] || radius != p[2]) {
            signal = mymuse::response(src, reference, recipe.mode, recipe.radius);
            mode = p[0]; radius = p[2];
        }
        try {
            auto result = mymuse::segment(signal, recipe);
            send(int(result.regions.size()));
            writeBytes(result.regions.data(), result.regions.size() * sizeof(mymuse::Region));
            writeBytes(result.mask.data, result.mask.total());
        } catch (const std::length_error&) { send(-1); }
        if (std::fflush(stdout)) return 3;
    }
    return 0;
} catch (const std::exception&) {
    return 4;
}
