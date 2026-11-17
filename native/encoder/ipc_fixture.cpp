// Test executable. The mode is selected by the name of its staged copy.
#include <array>
#include <csignal>
#include <cstdio>
#include <string_view>
#include <unistd.h>
#include <cstdlib>

int main(int argc, char** argv) {
    if (argc != 3) return 2;
    std::string_view mode(argv[0]);
    mode = mode.substr(mode.find_last_of('/') + 1);
    if (mode == "stderr") {
        std::array<char, 4096> noise{};
        for (int i = 0; i < 128; ++i)
            if (std::fwrite(noise.data(), 1, noise.size(), stderr) != noise.size()) return 3;
        std::fflush(stderr);
    }
    while (std::getchar() != EOF) { }
    if (mode == "hang") for (;;) pause();
    if (mode == "crash") std::raise(SIGKILL);
    std::array<unsigned char, 8> response{1, 0, 1, 0, 0, 0, 42, 43};
    size_t count = 7;
    if (mode == "truncated") count = 6;
    if (mode == "trailing") count = 8;
    if (mode == "length") response[5] = 1;
    if (mode == "version") response[0] = 2;
    if (mode == "status") response[1] = 99;
    if (mode == "rejected") { response[1] = 4; response[2] = 0; count = 6; }
    if (std::fwrite(response.data(), 1, count, stdout) != count || std::fflush(stdout) != 0) return 3;
    return mode == "exit" ? 7 : 0;
}
