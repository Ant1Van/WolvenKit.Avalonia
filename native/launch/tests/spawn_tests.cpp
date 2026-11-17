#include "../wk_spawn.h"

#include <array>
#include <cassert>
#include <cerrno>
#include <cstdlib>
#include <cstring>
#include <dirent.h>
#include <fcntl.h>
#include <signal.h>
#include <sys/wait.h>
#include <unistd.h>

int main(int argc, char** argv)
{
    if (argc == 2 && std::strcmp(argv[1], "--inspect") == 0) {
        char input{};
        assert(read(4, &input, 1) == 1 && input == 'x');
        assert(write(3, "status", 6) == 6);
        auto* descriptors = opendir("/proc/self/fd");
        assert(descriptors);
        while (const auto* entry = readdir(descriptors)) {
            const auto fd = std::atoi(entry->d_name);
            assert(fd <= 4 || fd == dirfd(descriptors));
        }
        closedir(descriptors);
        return 0;
    }

    const int null_fd = open("/dev/null", O_RDWR | O_CLOEXEC);
    assert(null_fd >= 0);
    std::array<int, 96> canaries{};
    for (auto& fd : canaries) {
        fd = open("/dev/null", O_RDONLY);
        assert(fd >= 0 && (fcntl(fd, F_GETFD) & FD_CLOEXEC) == 0);
    }
    int status[2], data[2];
    assert(pipe2(status, O_CLOEXEC) == 0 && pipe2(data, O_CLOEXEC) == 0);
    assert(write(data[1], "x", 1) == 1);
    char mode[] = "--inspect";
    char* command[] = {argv[0], mode, nullptr};
    char* environment[] = {nullptr};
    int pid = -1;
    assert(WK_SpawnSandbox("/proc/self/exe", command, environment,
        null_fd, null_fd, null_fd, status[1], data[0], &pid) == 0);
    assert(pid > 0);
    close(status[1]);
    char message[6]{};
    assert(read(status[0], message, sizeof(message)) == 6);
    assert(std::memcmp(message, "status", sizeof(message)) == 0);
    int exit_status = -1;
    assert(waitpid(pid, &exit_status, 0) == pid && WIFEXITED(exit_status) && WEXITSTATUS(exit_status) == 0);
    assert(WK_SpawnSandbox("/nonexistent/wk-test", command, environment,
        null_fd, null_fd, null_fd, status[0], data[0], &pid) == ENOENT);
    assert(pid == -1);
    close(status[0]);
    close(data[0]);
    close(data[1]);
    close(null_fd);
    for (const auto fd : canaries)
        close(fd);
}
