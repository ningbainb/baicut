// Application-local WinRT activation bridge. The video effect itself is in
// BaiCut.Media.Windows. Loaded only in BaiCut and its own media probes.
// No registration, C runtime, shared state between processes or global hooks.
typedef int (__stdcall *ActivationFactory)(void *className, void **result);
static ActivationFactory volatile factory;

__declspec(dllexport) void __stdcall SetFactory(ActivationFactory callback)
{
    factory = callback;
}

__declspec(dllexport) int __stdcall DllGetActivationFactory(void *name, void **result)
{
    if (!factory) {
        *result = 0;
        return (int)0x80040154u;
    }
    return factory(name, result);
}

__declspec(dllexport) int __stdcall DllCanUnloadNow(void)
{
    return 1; // The managed factory delegate is valid for the life of this process.
}
