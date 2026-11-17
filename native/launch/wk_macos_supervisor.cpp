#include <cerrno>
#include <cstdio>
#include <cstdlib>
#include <fcntl.h>
#include <libproc.h>
#include <signal.h>
#include <spawn.h>
#include <sys/event.h>
#include <sys/proc_info.h>
#include <sys/wait.h>
#include <unistd.h>

extern char** environ;

namespace {
constexpr char sandbox[] = "/usr/bin/sandbox-exec";

bool report(int fd, const char* record, int size)
{
    if (size <= 0 || size >= 128)
        return false;
    ssize_t written;
    do {
        written = write(fd, record, static_cast<size_t>(size));
    } while (written < 0 && errno == EINTR);
    return written == size;
}

int spawn_worker(char** args, pid_t& child)
{
    posix_spawnattr_t attributes;
    int error = posix_spawnattr_init(&attributes);
    if (error)
        return error;
    sigset_t defaults;
    sigemptyset(&defaults);
    sigaddset(&defaults, SIGPIPE);
    if (!(error = posix_spawnattr_setsigdefault(&attributes, &defaults)))
        error = posix_spawnattr_setflags(&attributes, POSIX_SPAWN_CLOEXEC_DEFAULT | POSIX_SPAWN_SETSIGDEF);

    posix_spawn_file_actions_t actions;
    if (!error && !(error = posix_spawn_file_actions_init(&actions))) {
        for (int fd = 0; fd < 3 && !error; ++fd)
            error = posix_spawn_file_actions_addinherit_np(&actions, fd);
        if (!error)
            error = posix_spawn_file_actions_addchdir(&actions, args[1]);
        char* command[] = {const_cast<char*>(sandbox), const_cast<char*>("-p"),
            args[2], args[3], args[4], args[5], nullptr};
        if (!error)
            error = posix_spawn(&child, sandbox, &actions, &attributes, command, environ);
        posix_spawn_file_actions_destroy(&actions);
    }
    posix_spawnattr_destroy(&attributes);
    return error;
}

int reap(pid_t child, int& result, int flags)
{
    int waited;
    do {
        waited = waitpid(child, &result, flags);
    } while (waited < 0 && errno == EINTR);
    return waited;
}
}

int main(int argc, char** argv)
{
    if (argc != 9 || signal(SIGPIPE, SIG_IGN) == SIG_ERR || signal(SIGCHLD, SIG_DFL) == SIG_ERR)
        return 2;
    const int life = atoi(argv[6]);
    const int status = atoi(argv[7]);
    const int diagnostics = atoi(argv[8]);
    if (life < 3 || status <= life || (diagnostics != -1 && diagnostics <= status) ||
        fcntl(status, F_SETFL, O_NONBLOCK) < 0)
        return 2;

    const int queue = kqueue();
    struct kevent change{}, event{};
    const struct timespec immediate{};
    EV_SET(&change, life, EVFILT_READ, EV_ADD, 0, 0, nullptr);
    if (queue < 0 || kevent(queue, &change, 1, nullptr, 0, nullptr) < 0)
        return 2;
    int pending = kevent(queue, nullptr, 0, &event, 1, &immediate);
    if (pending != 0) {
        constexpr char noChild[] = "not-started\n";
        report(status, noChild, sizeof(noChild) - 1);
        return pending > 0 ? 0 : 2;
    }

    pid_t child{};
    const int error = spawn_worker(argv, child);
    for (int fd = 0; fd < 3; ++fd)
        close(fd);
    char record[128]{};
    if (error) {
        report(status, record, snprintf(record, sizeof(record), "error %d\n", error));
        return 0; // No child was created.
    }

    proc_bsdinfo identity{};
    bool monitored = proc_pidinfo(child, PROC_PIDTBSDINFO, 0, &identity, sizeof(identity)) == sizeof(identity) &&
        identity.pbi_ppid == static_cast<unsigned>(getpid());
    EV_SET(&change, child, EVFILT_PROC, EV_ADD, NOTE_EXIT, 0, nullptr);
    if (monitored)
        monitored = kevent(queue, &change, 1, nullptr, 0, nullptr) == 0;

    int result{};
    int waited = reap(child, result, WNOHANG);
    bool published = false;
    if (waited == 0 && monitored && kevent(queue, nullptr, 0, &event, 1, &immediate) == 0) {
        published = report(status, record, snprintf(record, sizeof(record), "ready %d %llu %llu\n",
            child, identity.pbi_start_tvsec, identity.pbi_start_tvusec));
        EV_SET(&change, status, EVFILT_WRITE, EV_ADD | EV_CLEAR, 0, 0, nullptr);
        if (published && kevent(queue, &change, 1, nullptr, 0, nullptr) == 0) {
            do {
                pending = kevent(queue, nullptr, 0, &event, 1, nullptr);
            } while ((pending < 0 && errno == EINTR) ||
                (pending == 1 && event.filter == EVFILT_WRITE && !(event.flags & (EV_EOF | EV_ERROR))));
            if (pending == 1 && event.filter == EVFILT_PROC && !(event.flags & EV_ERROR))
                waited = reap(child, result, 0);
        }
    }

    // Until waitpid returns this child, its PID cannot be recycled. Only this thread reaps it.
    if (waited == 0) {
        if (kill(child, SIGKILL) < 0 && errno != ESRCH)
            return 3;
        waited = reap(child, result, 0);
    }
    if (waited != child)
        return 3;

    const int size = snprintf(record, sizeof(record), "%s %d %d\n",
        published ? "reaped" : "startup-reaped", child, result);
    report(status, record, size);
    const int diagnosticSize = snprintf(record, sizeof(record), "WK_MAC_REAPED supervisor=%d waitpid=%d status=%d\n",
        getpid(), child, result);
    // The observer supplies nonblocking stderr. Do not change shared stderr flags.
    const int diagnosticFlags = diagnostics < 0 ? -1 : fcntl(diagnostics, F_GETFL);
    if (diagnosticFlags >= 0 && (diagnosticFlags & O_NONBLOCK))
        report(diagnostics, record, diagnosticSize);
    return 0; // The status record confirms that there is no unreaped child.
}
