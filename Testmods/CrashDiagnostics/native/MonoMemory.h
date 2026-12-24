// Included by Native.cpp to share its Unity-Mono ABI and file identity checks.
namespace {
namespace memory {
constexpr uint32_t SampleSlots = 1536, BeforeSlots = 1024, AfterSlots = 512;
constexpr uint32_t GcSlots = 4096, HeaderPage = 4096;
constexpr uint64_t GrowthWindowMs = 20'000, PostWindowMs = 16'000;
constexpr uint64_t TriggerBytes = 256ULL * 1024 * 1024;
constexpr uint32_t SampleStride = 256 * 1024;
constexpr LONG64 SampleSpacingMs = 32;

struct Sample {
    uint64_t checksum, sequence, epoch, utc;
    uint32_t thread, size, depth, framesVisited;
    char type[72], frames[6][108];
};
struct GcEvent {
    uint64_t checksum, sequence, utc;
    uint32_t event, generation, thread, serial;
    uint64_t reserved[3];
};
struct Incident {
    uint64_t epoch, utc, firstSequence, written, growthBytes, lastUtc;
};
struct Header {
    uint64_t checksum, sequence;
    uint32_t fileBytes, processId;
    uint64_t utc, recentSequence, gcSequence, candidates, gated, contention, stackFailures, error;
    Incident incidents[3];
    char reserved[24];
};
static_assert(sizeof(Sample) == 768 && sizeof(GcEvent) == 64 && sizeof(Header) == 256,
              "Windows x64, little-endian journal schema v1");
constexpr uint32_t GcOffset = HeaderPage + 4 * SampleSlots * sizeof(Sample);
constexpr uint32_t FileBytes = GcOffset + GcSlots * sizeof(GcEvent);
static_assert(FileBytes < 5 * 1024 * 1024, "allocation evidence disk budget");

using AllocCallback = void (__cdecl*)(void*,void*);
using GcCallback = void (__cdecl*)(void*,int,uint32_t,int);
using StackCallback = int (__cdecl*)(void*,int32_t,int32_t,int,void*);
using SetAlloc = void (__cdecl*)(void*,AllocCallback);
using SetGc = void (__cdecl*)(void*,GcCallback);
using Enable = int (__cdecl*)();
using Size = uint32_t (__cdecl*)(void*);
using Text = const char* (__cdecl*)(void*);
using Walk = void (__cdecl*)(StackCallback,void*);
struct Mono {
    ProfCreateFn create;
    SetAlloc setAlloc;
    SetGc setGc;
    Enable enable;
    Size objectSize;
    PtrArgFn objectClass, methodClass, classImage;
    Text methodName, className, classNamespace, imageName;
    Walk walk;
};
struct Observation {
    uint64_t ms, heap;
    int gc;
};
struct Trigger {
    uint64_t epoch, utc, atSequence, growthBytes, episode;
};

Mono mono{};
SRWLOCK sampleLock = SRWLOCK_INIT, gcLock = SRWLOCK_INIT, inputLock = SRWLOCK_INIT;
volatile LONG active = 0, stopping = 0;
volatile LONG64 lastSample = 0, candidates = 0, gated = 0, contention = 0, stackFailures = 0;
Sample samples[SampleSlots]{}, readerSamples[SampleSlots]{}, blockSamples[SampleSlots]{};
GcEvent events[GcSlots]{}, blockGc[GcSlots]{};
uint64_t sampleSequence = 0, gcSequence = 0;
Observation history[32]{};
size_t historyCount = 0;
bool inEpisode = false;
uint64_t episode = 0, triggerSequence = 0, lastGrowthMs = 0;
Trigger triggers[3]{};
HANDLE file = INVALID_HANDLE_VALUE, wake = nullptr, worker = nullptr;
__declspec(thread) bool walking = false;
__declspec(thread) uint32_t allocationBudget = SampleStride;
__declspec(thread) uint32_t samplerState = 0;
static_assert(sizeof(samples) + sizeof(readerSamples) + sizeof(blockSamples) +
              sizeof(events) + sizeof(blockGc) < 5 * 1024 * 1024, "allocation recording RAM");

template<typename T> uint64_t Checksum(const T& value) {
    uint64_t hash = 14695981039346656037ULL;
    const auto* bytes = reinterpret_cast<const unsigned char*>(&value);
    for (size_t i = sizeof(value.checksum); i < sizeof(value); ++i) {
        hash ^= bytes[i];
        hash *= 1099511628211ULL;
    }
    return hash;
}

void Append(char*& to, size_t& remaining, const char* value) {
    if (!value) return;
    while (remaining > 1 && *value) {
        *to++ = *value++;
        --remaining;
    }
    *to = 0;
}

template<size_t N> void Label(char (&target)[N], void* klass, void* method) {
    if (!klass) return;
    char* out = target;
    size_t left = N;
    if (void* image = mono.classImage(klass)) {
        Append(out,left,mono.imageName(image));
        Append(out,left,"!");
    }
    const auto* ns = mono.classNamespace(klass);
    if (ns && *ns) {
        Append(out,left,ns);
        Append(out,left,".");
    }
    Append(out,left,mono.className(klass));
    if (method) {
        Append(out,left,":");
        Append(out,left,mono.methodName(method));
    }
}

int __cdecl WalkFrame(void* method, int32_t, int32_t, int managed, void* context) {
    auto& sample = *static_cast<Sample*>(context);
    ++sample.framesVisited;
    if (managed && method) {
        Label(sample.frames[sample.depth],mono.methodClass(method),method);
        ++sample.depth;
    }
    return sample.depth == _countof(sample.frames) || sample.framesVisited >= 24;
}

void __cdecl Allocation(void*, void* object) {
    if (!object || walking || !active) return;
    const uint32_t bytes = mono.objectSize(object);
    if (bytes < allocationBudget) {
        allocationBudget -= bytes;
        return;
    }
    // Vary the byte interval so repeated allocation sequences don't always sample
    // the same operation. The range is bounded to 128–384 KiB per thread.
    if (!samplerState) samplerState = GetCurrentThreadId() | 1;
    samplerState ^= samplerState << 13;
    samplerState ^= samplerState >> 17;
    samplerState ^= samplerState << 5;
    allocationBudget = SampleStride / 2 + (samplerState & (SampleStride-1));
    InterlockedIncrement64(&candidates);
    const auto now = static_cast<LONG64>(GetTickCount64());
    const LONG64 previous = InterlockedCompareExchange64(&lastSample,0,0);
    if (now - previous < SampleSpacingMs ||
        InterlockedCompareExchange64(&lastSample,now,previous) != previous) {
        InterlockedIncrement64(&gated);
        return;
    }
    Sample sample{};
    sample.utc = cd::UtcNow();
    sample.thread = GetCurrentThreadId();
    sample.size = bytes;
    walking = true;
    __try {
        // Resolve names while Mono owns every frame. No Mono handles leave this callback.
        Label(sample.type,mono.objectClass(object),nullptr);
        mono.walk(WalkFrame,&sample);
    } __except(EXCEPTION_EXECUTE_HANDLER) {
        sample.depth = 0;
        InterlockedIncrement64(&stackFailures);
    }
    walking = false;
    if (!TryAcquireSRWLockExclusive(&sampleLock)) {
        InterlockedIncrement64(&contention);
        return;
    }
    sample.sequence = ++sampleSequence;
    samples[(sample.sequence - 1) % SampleSlots] = sample;
    ReleaseSRWLockExclusive(&sampleLock);
}

void __cdecl Collection(void*, int stage, uint32_t generation, int serial) {
    // Both events can be called with the world suspended. Never wait for another thread.
    if (!active || (stage != 0 && stage != 5)) return;
    if (!TryAcquireSRWLockExclusive(&gcLock)) {
        InterlockedIncrement64(&contention);
        return;
    }
    const uint64_t sequence = ++gcSequence;
    GcEvent& event = events[(sequence-1) % GcSlots];
    event = {};
    event.sequence = sequence;
    event.utc = cd::UtcNow();
    event.event = uint32_t(stage);
    event.generation = generation;
    event.thread = GetCurrentThreadId();
    event.serial = serial != 0;
    ReleaseSRWLockExclusive(&gcLock);
}

bool WriteAt(DWORD offset, const void* bytes, DWORD size) {
    LARGE_INTEGER at{};
    at.QuadPart = offset;
    DWORD written = 0;
    if (!SetFilePointerEx(file,at,nullptr,FILE_BEGIN) || !WriteFile(file,bytes,size,&written,nullptr))
        return false;
    if (written == size) return true;
    SetLastError(ERROR_WRITE_FAULT);
    return false;
}

template<typename Record> bool WriteRing(uint32_t offset, const Record* source, Record* block,
                                       uint32_t slots, uint64_t first, uint64_t last) {
    for (uint64_t seq = first; seq <= last;) {
        const uint32_t slot = static_cast<uint32_t>((seq-1) % slots);
        const uint32_t count = static_cast<uint32_t>(std::min(uint64_t(slots-slot),last-seq+1));
        for (uint32_t i = 0; i < count; ++i) {
            block[i] = source[slot+i];
            block[i].checksum = Checksum(block[i]);
        }
        if (!WriteAt(offset + slot * static_cast<uint32_t>(sizeof(Record)),block,
                     count * static_cast<uint32_t>(sizeof(Record)))) return false;
        seq += count;
    }
    return true;
}

uint64_t Earliest(uint64_t sequence, uint32_t slots) {
    return sequence <= slots ? 1 : sequence - slots + 1;
}

bool WriteIncident(uint32_t index, Incident& state, const Trigger& trigger, uint64_t sequence) {
    if (!trigger.epoch) return true;
    if (state.epoch != trigger.epoch) {
        const uint64_t first = std::max(Earliest(trigger.atSequence,BeforeSlots),Earliest(sequence,SampleSlots));
        state = {trigger.epoch,trigger.utc,first,first-1,trigger.growthBytes,trigger.utc + PostWindowMs * 10'000};
    }
    state.growthBytes = trigger.growthBytes;
    const uint64_t start = std::max(Earliest(sequence,SampleSlots),state.written+1);
    const uint64_t last = std::min(sequence,trigger.atSequence+AfterSlots);
    uint32_t count = 0;
    for (uint64_t seq = start; seq <= last && seq - state.firstSequence < SampleSlots; ++seq) {
        const auto& sample = readerSamples[(seq-1) % SampleSlots];
        if (sample.utc > state.lastUtc) break;
        blockSamples[count] = sample;
        blockSamples[count].epoch = state.epoch;
        blockSamples[count].checksum = Checksum(blockSamples[count]);
        ++count;
    }
    if (!count) return true;
    const auto offset = HeaderPage + ((index+1)*SampleSlots + static_cast<uint32_t>(start-state.firstSequence)) *
        static_cast<uint32_t>(sizeof(Sample));
    if (!WriteAt(offset,blockSamples,count * static_cast<uint32_t>(sizeof(Sample)))) return false;
    state.written = start + count - 1;
    return true;
}

DWORD WINAPI Writer(void*) {
    Header header{};
    header.fileBytes = FileBytes;
    header.processId = GetCurrentProcessId();
    uint64_t savedGc = 0, savedSamples = 0;
    for (;;) {
        const DWORD wait = WaitForSingleObject(wake,2000);
        if (wait != WAIT_OBJECT_0 && wait != WAIT_TIMEOUT) return GetLastError();
        const bool finalize = stopping != 0;
        Trigger pending[3];
        AcquireSRWLockShared(&inputLock);
        memcpy(pending,triggers,sizeof(pending));
        ReleaseSRWLockShared(&inputLock);
        AcquireSRWLockShared(&sampleLock);
        const uint64_t sequence = sampleSequence;
        memcpy(readerSamples,samples,sizeof(samples));
        ReleaseSRWLockShared(&sampleLock);
        AcquireSRWLockShared(&gcLock);
        const uint64_t lastGc = gcSequence;
        memcpy(blockGc,events,sizeof(events));
        ReleaseSRWLockShared(&gcLock);
        bool ok = WriteRing(HeaderPage,readerSamples,blockSamples,SampleSlots,
                            std::max(savedSamples+1,Earliest(sequence,SampleSlots)),sequence);
        if (ok) savedSamples = sequence;
        if (ok) {
            const uint64_t first = std::max(savedGc+1,Earliest(lastGc,GcSlots));
            for (uint64_t seq = first; seq <= lastGc;) {
                const uint32_t slot = static_cast<uint32_t>((seq-1) % GcSlots);
                const uint32_t count = static_cast<uint32_t>(std::min(uint64_t(GcSlots-slot),lastGc-seq+1));
                for (uint32_t i = 0; i < count; ++i) blockGc[slot+i].checksum = Checksum(blockGc[slot+i]);
                ok = WriteAt(GcOffset + slot * static_cast<uint32_t>(sizeof(GcEvent)),blockGc+slot,
                             count * static_cast<uint32_t>(sizeof(GcEvent)));
                if (!ok) break;
                seq += count;
            }
            if (ok) savedGc = lastGc;
        }
        for (uint32_t i = 0; ok && i < _countof(header.incidents); ++i)
            ok = WriteIncident(i,header.incidents[i],pending[i],sequence);
        header.error = ok ? 0 : GetLastError();
        header.utc = cd::UtcNow();
        header.recentSequence = savedSamples;
        header.gcSequence = savedGc;
        header.candidates = InterlockedCompareExchange64(&candidates,0,0);
        header.gated = InterlockedCompareExchange64(&gated,0,0);
        header.contention = InterlockedCompareExchange64(&contention,0,0);
        header.stackFailures = InterlockedCompareExchange64(&stackFailures,0,0);
        ++header.sequence;
        header.checksum = Checksum(header);
        WriteAt(64 + uint32_t(header.sequence % 2) * sizeof(Header),&header,sizeof(Header));
        FlushFileBuffers(file);
        if (finalize) {
            CloseHandle(file);
            return 0;
        }
    }
}

bool Resolve(HMODULE module) {
#define CD_MONO(member, exportName) \
    mono.member = reinterpret_cast<decltype(mono.member)>(GetProcAddress(module,exportName)); \
    if (!mono.member) return false;
    CD_MONO(create,"mono_profiler_create");
    CD_MONO(setAlloc,"mono_profiler_set_gc_allocation_callback");
    CD_MONO(setGc,"mono_profiler_set_gc_event_callback");
    CD_MONO(enable,"mono_profiler_enable_allocations");
    CD_MONO(objectSize,"mono_object_get_size");
    CD_MONO(objectClass,"mono_object_get_class");
    CD_MONO(methodClass,"mono_method_get_class");
    CD_MONO(classImage,"mono_class_get_image");
    CD_MONO(methodName,"mono_method_get_name");
    CD_MONO(className,"mono_class_get_name");
    CD_MONO(classNamespace,"mono_class_get_namespace");
    CD_MONO(imageName,"mono_image_get_name");
    CD_MONO(walk,"mono_stack_walk_no_il");
#undef CD_MONO
    return true;
}

void Observe(uint64_t heap, int gc) {
    const uint64_t now = GetTickCount64();
    AcquireSRWLockExclusive(&inputLock);
    if (historyCount && (gc != history[historyCount-1].gc ||
        (heap < history[historyCount-1].heap && history[historyCount-1].heap-heap >= TriggerBytes))) {
        historyCount = 0;
        inEpisode = false;
    }
    size_t expired = 0;
    while (expired < historyCount && (now-history[expired].ms > GrowthWindowMs ||
                                     historyCount-expired >= _countof(history))) ++expired;
    if (expired) {
        historyCount -= expired;
        memmove(history,history+expired,historyCount*sizeof(Observation));
    }
    const uint64_t growth = historyCount && heap > history[0].heap ? heap-history[0].heap : 0;
    if (inEpisode && now-lastGrowthMs > GrowthWindowMs) inEpisode = false;
    if (growth >= TriggerBytes) {
        lastGrowthMs = now;
        AcquireSRWLockShared(&sampleLock);
        const auto at = sampleSequence;
        ReleaseSRWLockShared(&sampleLock);
        if (!inEpisode) {
            inEpisode = true;
            ++episode;
            Trigger event{++triggerSequence,cd::UtcNow(),at,growth,episode};
            if (!triggers[0].epoch) triggers[0] = event;
            triggers[2] = event;
        }
        if (triggers[0].episode == episode && growth > triggers[0].growthBytes) triggers[0].growthBytes = growth;
        if (growth > triggers[2].growthBytes) triggers[2].growthBytes = growth;
        if (growth > triggers[1].growthBytes) {
            if (triggers[1].episode == episode) triggers[1].growthBytes = growth;
            else triggers[1] = {++triggerSequence,cd::UtcNow(),at,growth,episode};
        }
    }
    history[historyCount++] = {now,heap,gc};
    ReleaseSRWLockExclusive(&inputLock);
    SetEvent(wake);
}
}
}

uint32_t WINAPI CD_StartMonoMemory(const wchar_t* path, const wchar_t* nonce) {
    using namespace memory;
    if (!path || !nonce || wcsnlen(nonce,33) != 32) return ERROR_INVALID_PARAMETER;
    char identity[64] = "CDMONO1,";
    for (size_t i = 0; i < 32; ++i) {
        wchar_t ch = nonce[i];
        if (!((ch >= L'0' && ch <= L'9') || (ch >= L'a' && ch <= L'f'))) return ERROR_INVALID_PARAMETER;
        identity[8+i] = static_cast<char>(ch);
    }
    identity[40] = '\n';
    AcquireSRWLockExclusive(&initLock);
    if (file != INVALID_HANDLE_VALUE) {
        ReleaseSRWLockExclusive(&initLock);
        return ERROR_ALREADY_INITIALIZED;
    }
    HMODULE module = GetModuleHandleW(L"mono-2.0-bdwgc.dll");
    DWORD error = ERROR_SUCCESS;
    if (!module || !TestedMono(module) || !Resolve(module)) error = ERROR_NOT_SUPPORTED;
    if (!error) {
        const auto fullPath = Extended(path);
        file = CreateFileW(fullPath.c_str(),GENERIC_WRITE,FILE_SHARE_READ|FILE_SHARE_DELETE,nullptr,
                           CREATE_ALWAYS,FILE_ATTRIBUTE_NORMAL|FILE_FLAG_OPEN_REPARSE_POINT,nullptr);
        if (file == INVALID_HANDLE_VALUE) error = GetLastError();
    }
    if (!error && !WriteAt(0,identity,sizeof(identity))) error = GetLastError();
    LARGE_INTEGER end{};
    end.QuadPart = FileBytes;
    if (!error && (!SetFilePointerEx(file,end,nullptr,FILE_BEGIN) || !SetEndOfFile(file))) error = GetLastError();
    void* handle = nullptr;
    if (!error && (!(handle=mono.create(nullptr)) || !mono.enable())) error = ERROR_NOT_SUPPORTED;
    if (!error) {
        wake = CreateEventW(nullptr,FALSE,FALSE,nullptr);
        if (!wake) error = GetLastError();
    }
    if (!error) {
        worker = CreateThread(nullptr,128*1024,Writer,nullptr,STACK_SIZE_PARAM_IS_A_RESERVATION,nullptr);
        if (!worker) error = GetLastError();
    }
    if (!error) {
        InterlockedExchange(&active,1);
        mono.setGc(handle,Collection);
        mono.setAlloc(handle,Allocation);
        SetEvent(wake);
    } else {
        if (wake) { CloseHandle(wake); wake = nullptr; }
        if (file != INVALID_HANDLE_VALUE) { CloseHandle(file); file = INVALID_HANDLE_VALUE; }
    }
    ReleaseSRWLockExclusive(&initLock);
    return error;
}

void WINAPI CD_ObserveMonoMemory(int64_t heap, int gc) {
    if (memory::active && heap >= 0 && gc >= 0) memory::Observe(uint64_t(heap),gc);
}

void WINAPI CD_StopMonoMemory() {
    using namespace memory;
    if (!InterlockedExchange(&active,0)) return;
    InterlockedExchange(&stopping,1);
    SetEvent(wake);
    // This runs only during real game shutdown. A stalled I/O worker must not block exit.
    WaitForSingleObject(worker,1000);
}
