/* Test-only native thread entry. No managed frames, runtime imports, or process-exit calls. */
__declspec(dllexport) unsigned long WolvenKitCrashThread(void *context)
{
    (void)context;
    __builtin_trap();
}
