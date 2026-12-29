#define WIN32_LEAN_AND_MEAN
#define _WIN32_WINNT 0x0A00
#include <windows.h>
#include <userenv.h>
#include <sddl.h>
#include <aclapi.h>
#include <stdio.h>
#include <string>
#include <vector>

// The supervisor has no JS engine. Only the capability-free AppContainer
// child parses scripts. Its sole protocol is a framed UTF-16 request and a
// bounded UTF-16 reply. The parent validates every field against the grants.
static bool readAll(void* data, DWORD size) {
    auto p = static_cast<BYTE*>(data);
    while (size) {
        DWORD n;
        if (!ReadFile(GetStdHandle(STD_INPUT_HANDLE), p, size, &n, nullptr) || !n) return false;
        size -= n;
        p += n;
    }
    return true;
}

// Run Promise continuations in the same constrained worker and callback deadline.
struct Microtasks {
    std::vector<void*> queue;
    int (*retain)(void*, unsigned*);
};
static void enqueue(void* job, void* data) {
    auto& tasks = *static_cast<Microtasks*>(data);
    if (tasks.queue.size() >= 4096 || tasks.retain(job, nullptr)) ExitProcess(29);
    tasks.queue.push_back(job);
}

static int runScript() {
    HMODULE js = LoadLibraryExW(L"Chakra.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!js) return 20;
#pragma warning(push)
#pragma warning(disable:4191)
#define IMPORT(name, ...) auto name = reinterpret_cast<int (*)(__VA_ARGS__)>(GetProcAddress(js, #name)); if (!name) return 21
    IMPORT(JsCreateRuntime, unsigned, void*, void**);
    IMPORT(JsSetRuntimeMemoryLimit, void*, size_t);
    IMPORT(JsCreateContext, void*, void**);
    IMPORT(JsSetCurrentContext, void*);
    IMPORT(JsRunScript, const wchar_t*, size_t, const wchar_t*, void**);
    IMPORT(JsSetPromiseContinuationCallback, void (*)(void*,void*), void*);
    IMPORT(JsCallFunction, void*, void**, unsigned short, void**);
    IMPORT(JsGetUndefinedValue, void**);
    IMPORT(JsAddRef, void*, unsigned*);
    IMPORT(JsRelease, void*, unsigned*);
    IMPORT(JsStringToPointer, void*, const wchar_t**, size_t*);
#pragma warning(pop)
    void *runtime, *context;
    // No background work, JIT or dynamic code generation.
    if (JsCreateRuntime(1 | 8 | 16, nullptr, &runtime) ||
        JsSetRuntimeMemoryLimit(runtime, 48 * 1024 * 1024) ||
        JsCreateContext(runtime, &context) || JsSetCurrentContext(context)) return 22;
    Microtasks tasks{{},JsAddRef};
    void* undefined;
    if (JsGetUndefinedValue(&undefined) || JsSetPromiseContinuationCallback(enqueue,&tasks)) return 22;
    DWORD length;
    size_t sequence = 0;
    while (readAll(&length, sizeof(length))) {
        if (!length || length > 16 * 1024 * 1024) return 23;
        std::wstring script(length, 0);
        if (!readAll(&script[0], length * 2)) return 24;
        void* result;
        const wchar_t* text;
        size_t count;
        if (JsRunScript(script.c_str(), ++sequence, L"community.js", &result) ||
            JsStringToPointer(result, &text, &count) || !count || count > 4 * 1024 * 1024) return 25;
        // JsRT may collect the previous result while a continuation runs.
        std::wstring reply(text, count);
        for (size_t i = 0; i < tasks.queue.size(); ++i) {
            void* job = tasks.queue[i];
            void* ignored;
            if (JsCallFunction(job, &undefined, 1, &ignored) || JsRelease(job, nullptr)) return 26;
        }
        tasks.queue.clear();
        DWORD sent, bytes = DWORD(count * sizeof(wchar_t));
        HANDLE output = GetStdHandle(STD_OUTPUT_HANDLE);
        if (!WriteFile(output, &bytes, sizeof(bytes), &sent, nullptr) || sent != sizeof(bytes) ||
            !WriteFile(output, reply.data(), bytes, &sent, nullptr) || sent != bytes) return 27;
    }
    return 0;
}

static int supervise() {
    // Use a distinct package SID per instance. No network, file or device
    // capabilities, no inherited environment and no other inherited handles.
    wchar_t file[1024], identity[96];
    DWORD size = GetModuleFileNameW(nullptr, file, _countof(file));
    if (!size || size >= _countof(file)) return 2;
    swprintf_s(identity, L"CordPlus.Script.%lu.%llu", GetCurrentProcessId(), GetTickCount64());
    SECURITY_CAPABILITIES caps{};
    if (FAILED(CreateAppContainerProfile(identity, identity, identity, nullptr, 0, &caps.AppContainerSid)))
        return 3;
    struct Profile {
        const wchar_t* name;
        ~Profile() { DeleteAppContainerProfile(name); }
    } profile{identity};
    PACL oldAcl, newAcl;
    PSECURITY_DESCRIPTOR descriptor;
    if (GetNamedSecurityInfoW(file, SE_FILE_OBJECT, DACL_SECURITY_INFORMATION, nullptr, nullptr,
                              &oldAcl, nullptr, &descriptor)) return 4;
    EXPLICIT_ACCESSW permit{};
    permit.grfAccessPermissions = FILE_GENERIC_READ | FILE_GENERIC_EXECUTE;
    permit.grfAccessMode = GRANT_ACCESS;
    permit.Trustee.TrusteeForm = TRUSTEE_IS_SID;
    permit.Trustee.ptstrName = static_cast<LPWSTR>(caps.AppContainerSid);
    if (SetEntriesInAclW(1, &permit, oldAcl, &newAcl) ||
        SetNamedSecurityInfoW(file, SE_FILE_OBJECT, DACL_SECURITY_INFORMATION, nullptr, nullptr, newAcl, nullptr))
        return 5;

    HANDLE job = CreateJobObjectW(nullptr, nullptr);
    JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits{};
    limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE |
        JOB_OBJECT_LIMIT_ACTIVE_PROCESS | JOB_OBJECT_LIMIT_PROCESS_MEMORY;
    limits.BasicLimitInformation.ActiveProcessLimit = 1;
    limits.ProcessMemoryLimit = 160 * 1024 * 1024;
    if (!job || !SetInformationJobObject(job, JobObjectExtendedLimitInformation, &limits, sizeof(limits))) return 6;
    HANDLE handles[] = {GetStdHandle(STD_INPUT_HANDLE), GetStdHandle(STD_OUTPUT_HANDLE)};
    STARTUPINFOEXW si{};
    si.StartupInfo.cb = sizeof(si);
    si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
    si.StartupInfo.hStdInput = handles[0];
    si.StartupInfo.hStdError = si.StartupInfo.hStdOutput = handles[1];
    SIZE_T bytes = 0;
    InitializeProcThreadAttributeList(nullptr, 3, 0, &bytes);
    std::vector<BYTE> storage(bytes);
    si.lpAttributeList = reinterpret_cast<LPPROC_THREAD_ATTRIBUTE_LIST>(storage.data());
    auto set = [&](DWORD_PTR key, void* value, size_t length) {
        return UpdateProcThreadAttribute(si.lpAttributeList, 0, key, value, length, nullptr, nullptr);
    };
    if (!InitializeProcThreadAttributeList(si.lpAttributeList, 3, 0, &bytes) ||
        !set(PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES, &caps, sizeof(caps)) ||
        !set(PROC_THREAD_ATTRIBUTE_HANDLE_LIST, handles, sizeof(handles)) ||
        !set(PROC_THREAD_ATTRIBUTE_JOB_LIST, &job, sizeof(job))) return 7;
    PROCESS_INFORMATION process{};
    wchar_t args[] = L"CommunityHost.exe --isolated";
    std::wstring env;
    for (auto key : {L"LOCALAPPDATA", L"SystemRoot", L"USERPROFILE", L"windir"}) {
        wchar_t value[1024];
        DWORD n = GetEnvironmentVariableW(key, value, _countof(value));
        if (!n || n >= _countof(value)) return 8;
        env += key;
        env += L'=';
        env += value;
        env += L'\0';
    }
    wchar_t system[MAX_PATH];
    if (!GetSystemDirectoryW(system, MAX_PATH)) return 8;
    if (!CreateProcessW(file, args, nullptr, nullptr, TRUE, EXTENDED_STARTUPINFO_PRESENT |
                        CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT, &env[0], system, &si.StartupInfo, &process))
        return 1000 + GetLastError();
    CloseHandle(handles[0]);
    CloseHandle(handles[1]);
    CloseHandle(process.hThread);
    wchar_t eventName[80];
    swprintf_s(eventName, L"Local\\CordPlus.Stop.%lu", GetCurrentProcessId());
    HANDLE stop = CreateEventW(nullptr, TRUE, FALSE, eventName);
    HANDLE waits[] = {process.hProcess, stop};
    if (WaitForMultipleObjects(2, waits, FALSE, INFINITE) != WAIT_OBJECT_0) {
        TerminateJobObject(job, 28);
        WaitForSingleObject(process.hProcess, 1000);
    }
    DWORD code = 9;
    GetExitCodeProcess(process.hProcess, &code);
    return int(code);
}

int wmain(int argc, wchar_t** argv) {
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);
    HANDLE token;
    DWORD isolated = 0, bytes;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token) ||
        !GetTokenInformation(token, TokenIsAppContainer, &isolated, sizeof(isolated), &bytes)) return 1;
    CloseHandle(token);
    if (argc == 2 && !wcscmp(argv[1], L"--isolated")) return isolated ? runScript() : 1;
    return argc == 1 && !isolated ? supervise() : 1;
}
