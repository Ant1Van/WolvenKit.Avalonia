#pragma once

#ifdef __cplusplus
extern "C" {
#endif

#define WK_SPAWN_API __attribute__((visibility("default")))

WK_SPAWN_API int WK_SpawnSandbox(const char* executable, char* const argv[], char* const envp[],
    int input_fd, int output_fd, int error_fd, int status_fd, int selected_read_fd, int* child_pid);
WK_SPAWN_API int WK_OpenSelected(const char* path, int* descriptor);
WK_SPAWN_API int WK_OpenPidfd(int pid, int* descriptor);
WK_SPAWN_API int WK_StopPidfd(int descriptor);
WK_SPAWN_API int WK_StopUnobservedChild(int pid);
WK_SPAWN_API int WK_PollSandbox(int pid, int* exited, int* exit_code);
WK_SPAWN_API int WK_MatchesFile(const char* path, const char* other, int* matches);

#ifdef __cplusplus
}
#endif
