#include "wk_spawn.h"

#include <array>
#include <cerrno>
#include <fcntl.h>
#include <linux/openat2.h>
#include <signal.h>
#include <spawn.h>
#include <sys/stat.h>
#include <sys/syscall.h>
#include <sys/wait.h>
#include <unistd.h>

namespace {
struct DuplicatedDescriptors {
    std::array<int, 5> values{-1, -1, -1, -1, -1};

    ~DuplicatedDescriptors()
    {
        for (const auto fd : values) {
            if (fd >= 0)
                close(fd);
        }
    }
};
}

int WK_SpawnSandbox(const char* executable, char* const argv[], char* const envp[],
    int input_fd, int output_fd, int error_fd, int status_fd, int selected_read_fd, int* child_pid)
{
    if (!child_pid)
        return EINVAL;
    *child_pid = -1;
    if (!executable || executable[0] != '/' || !argv || !argv[0] || !envp)
        return EINVAL;

    DuplicatedDescriptors duplicates;
    const std::array sources{input_fd, output_fd, error_fd, status_fd, selected_read_fd};
    for (std::size_t index = 0; index < sources.size(); ++index) {
        duplicates.values[index] = fcntl(sources[index], F_DUPFD_CLOEXEC, 5);
        if (duplicates.values[index] < 0)
            return errno;
    }

    posix_spawn_file_actions_t actions;
    int error = posix_spawn_file_actions_init(&actions);
    if (error)
        return error;

    for (int fd = 0; fd < static_cast<int>(duplicates.values.size()) && !error; ++fd)
        error = posix_spawn_file_actions_adddup2(&actions, duplicates.values[fd], fd);
    if (!error)
        error = posix_spawn_file_actions_addclosefrom_np(&actions, 5);
    pid_t pid{};
    if (!error)
        error = posix_spawn(&pid, executable, &actions, nullptr, argv, envp);
    posix_spawn_file_actions_destroy(&actions);
    if (!error)
        *child_pid = pid;
    return error;
}

int WK_OpenSelected(const char* path, int* descriptor)
{
    if (!descriptor)
        return EINVAL;
    *descriptor = -1;
    if (!path || path[0] != '/')
        return EINVAL;

    open_how options{};
    options.flags = O_RDONLY | O_CLOEXEC | O_NOFOLLOW | O_NONBLOCK;
    options.resolve = RESOLVE_NO_SYMLINKS | RESOLVE_NO_MAGICLINKS;
    const int fd = static_cast<int>(syscall(SYS_openat2, AT_FDCWD, path, &options, sizeof(options)));
    if (fd < 0)
        return errno;
    struct stat info{};
    const int status = fstat(fd, &info);
    if (status != 0 || !S_ISREG(info.st_mode)) {
        const int error = status != 0 ? errno : EINVAL;
        close(fd);
        return error;
    }
    *descriptor = fd;
    return 0;
}

int WK_OpenPidfd(int pid, int* descriptor)
{
    if (!descriptor)
        return EINVAL;
    *descriptor = -1;
    if (pid <= 0)
        return EINVAL;
    const int fd = static_cast<int>(syscall(SYS_pidfd_open, pid, 0));
    if (fd < 0)
        return errno;
    *descriptor = fd;
    return 0;
}

int WK_StopPidfd(int descriptor)
{
    return syscall(SYS_pidfd_send_signal, descriptor, SIGKILL, nullptr, 0) == 0 ? 0 : errno;
}

int WK_StopUnobservedChild(int pid)
{
    if (pid <= 0)
        return EINVAL;
    // This is only used before the parent starts any other waiter for its direct child.
    siginfo_t info{};
    int result;
    do {
        result = waitid(P_PID, static_cast<id_t>(pid), &info, WEXITED | WNOHANG | WNOWAIT);
    } while (result < 0 && errno == EINTR);
    if (result != 0)
        return errno;
    if (info.si_pid == 0 && kill(pid, SIGKILL) != 0 && errno != ESRCH)
        return errno;
    return 0;
}

int WK_PollSandbox(int pid, int* exited, int* exit_code)
{
    if (!exited || !exit_code || pid <= 0)
        return EINVAL;
    *exited = 0;
    *exit_code = 0;
    int status{};
    int result;
    do {
        result = waitpid(pid, &status, WNOHANG);
    } while (result < 0 && errno == EINTR);
    if (result < 0)
        return errno;
    if (result == 0)
        return 0;
    *exited = 1;
    *exit_code = WIFEXITED(status) ? WEXITSTATUS(status) : 128 + WTERMSIG(status);
    return 0;
}

int WK_MatchesFile(const char* path, const char* other, int* matches)
{
    if (!path || !other || !matches)
        return EINVAL;
    *matches = 0;
    struct stat first{}, second{};
    if (stat(path, &first) != 0 || stat(other, &second) != 0)
        return errno;
    *matches = first.st_dev == second.st_dev && first.st_ino == second.st_ino;
    return 0;
}
