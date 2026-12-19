/*
 * Runs a parity script against the original FMOD 3.75 fmod.dll (PE32) and prints one result line per call.
 * The BlitzCS parity tests run the same scripts against Blitz3DCS.Audio and compare the lines.
 *
 * Build (x86 Developer Command Prompt): cl /nologo /O2 oracle.c
 * Run:   oracle.exe path\to\fmod.dll script.fmod > script.expected
 * The script's directory is the working directory, so scripts name fixtures relatively.
 *
 * Script lines:  [~][$var =] FUNCTION arg ...      # comment
 *   arguments:   123  -1  0x40  (int)   1.5f (float)   "text" (string)   $var (an earlier result)
 *                &name:i4  &name:u2  &name:f3  &name:s64  (a zeroed buffer of 4 ints, 2 unsigned, 3 floats or
 *                64 chars; its contents are printed after the call)
 *   &name:pN is an int buffer printed as nz/0 (memory addresses differ between runs).
 *   ~ prints a nonzero integer result as "nz" (channel handles are not stable between runs).
 *   sleep MS     waits in real time.
 *   file NAME PATH   loads a file into a byte buffer &NAME (pass it as &NAME:b0).
 *   repeat N     runs the next call N times and prints only the last result.
 *   ! before a call runs it without printing.
 *   @peak        (an argument) is a DSP callback that records the peak of each mixed block it sees;
 *   peak         prints and resets those peaks (16-bit left and right).
 */
#define _CRT_SECURE_NO_WARNINGS
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "signatures.h"

typedef int(__stdcall *F0)(void);
typedef int(__stdcall *F1)(int);
typedef int(__stdcall *F2)(int, int);
typedef int(__stdcall *F3)(int, int, int);
typedef int(__stdcall *F4)(int, int, int, int);
typedef int(__stdcall *F5)(int, int, int, int, int);
typedef int(__stdcall *F6)(int, int, int, int, int, int);
typedef int(__stdcall *F7)(int, int, int, int, int, int, int);
typedef int(__stdcall *F8)(int, int, int, int, int, int, int, int);
typedef int(__stdcall *F9)(int, int, int, int, int, int, int, int, int);
typedef int(__stdcall *F13)(int, int, int, int, int, int, int, int, int, int, int, int, int);
typedef float(__stdcall *FF0)(void);

typedef struct { char name[32]; char kind; int count; unsigned char *data; } Buffer;
typedef struct { char name[32]; int value; } Variable;
static Buffer buffers[64];
static int bufferCount;
static Variable variables[256];
static int variableCount;
static HMODULE library;
static int peakInt[2];
static int peakBlocks;

static void *__stdcall PeakCallback(void *original, void *buffer, int length, void *userdata)
{
    /* With the no-sound outputs fmod 3.75 hands DSP units 16-bit interleaved stereo. */
    (void)original; (void)userdata;
    const short *pcm = (const short *)buffer;
    for (int i = 0; i < length * 2; i++)
    {
        int n = pcm[i] < 0 ? -pcm[i] : pcm[i];
        if (n > peakInt[i & 1]) peakInt[i & 1] = n;
    }
    peakBlocks++;
    return buffer;
}

static const Signature *Find(const char *name)
{
    for (int i = 0; i < (int)(sizeof Signatures / sizeof Signatures[0]); i++)
        if (strcmp(Signatures[i].name, name) == 0) return &Signatures[i];
    return NULL;
}

static FARPROC Export(const Signature *s)
{
    char decorated[96];
    sprintf(decorated, "_%s@%d", s->name, s->argc * 4);
    return GetProcAddress(library, decorated);
}

static Buffer *BufferNamed(const char *spec)
{
    char name[32]; char kind; int count;
    if (sscanf(spec, "&%31[^:]:%c%d", name, &kind, &count) != 3) return NULL;
    for (int i = 0; i < bufferCount; i++)
        if (strcmp(buffers[i].name, name) == 0) return &buffers[i];
    Buffer *b = &buffers[bufferCount++];
    strcpy(b->name, name);
    b->kind = kind;
    b->count = count;
    b->data = calloc(1, count * 4 + 4);
    return b;
}

static int *Variable_(const char *name, int create)
{
    for (int i = 0; i < variableCount; i++)
        if (strcmp(variables[i].name, name) == 0) return &variables[i].value;
    if (!create) return NULL;
    strcpy(variables[variableCount].name, name);
    return &variables[variableCount++].value;
}

static char *Token(char **cursor)
{
    char *p = *cursor;
    while (*p == ' ' || *p == '\t') p++;
    if (!*p || *p == '#') return NULL;
    char *start = p;
    if (*p == '"')
    {
        start = ++p;
        while (*p && *p != '"') p++;
        if (*p) *p++ = 0;
    }
    else
    {
        while (*p && *p != ' ' && *p != '\t') p++;
        if (*p) *p++ = 0;
    }
    *cursor = p;
    return start;
}

static void PrintBuffer(const Buffer *b)
{
    printf(" &%s=", b->name);
    if (b->kind == 'b') { for (int i = 0; i < b->count; i++) printf(i ? ",%d" : "%d", b->data[i]); return; }
    if (b->kind == 's') { printf("\"%s\"", (const char *)b->data); return; }
    for (int i = 0; i < b->count; i++)
    {
        if (i) printf(",");
        if (b->kind == 'f') printf("%.6g", ((float *)b->data)[i]);
        else if (b->kind == 'u') printf("%u", ((unsigned *)b->data)[i]);
        else if (b->kind == 'p') printf(((int *)b->data)[i] ? "nz" : "0");
        else printf("%d", ((int *)b->data)[i]);
    }
}

int main(int argc, char **argv)
{
    if (argc != 3) { fprintf(stderr, "usage: oracle fmod.dll script\n"); return 2; }
    char dll[MAX_PATH];
    GetFullPathNameA(argv[1], MAX_PATH, dll, NULL);
    FILE *script = fopen(argv[2], "r");
    if (!script) { fprintf(stderr, "cannot open %s\n", argv[2]); return 2; }
    char directory[MAX_PATH];
    GetFullPathNameA(argv[2], MAX_PATH, directory, NULL);
    *strrchr(directory, '\\') = 0;
    SetCurrentDirectoryA(directory);
    library = LoadLibraryA(dll);
    if (!library) { fprintf(stderr, "cannot load %s\n", dll); return 2; }
    const Signature *getError = Find("FSOUND_GetError");
    F0 GetError = (F0)Export(getError);

    char line[2048];
    int repeat = 1;
    while (fgets(line, sizeof line, script))
    {
        line[strcspn(line, "\r\n")] = 0;
        char *cursor = line;
        char *word = Token(&cursor);
        if (!word) continue;
        if (strcmp(word, "sleep") == 0) { Sleep(atoi(Token(&cursor))); continue; }
        if (strcmp(word, "repeat") == 0) { repeat = atoi(Token(&cursor)); continue; }
        if (strcmp(word, "peak") == 0)
        {
            printf("peak blocks=%d left=%d right=%d\n", peakBlocks, peakInt[0], peakInt[1]);
            peakInt[0] = peakInt[1] = 0; peakBlocks = 0;
            continue;
        }
        if (strcmp(word, "file") == 0)
        {
            char *name = Token(&cursor), *path = Token(&cursor);
            FILE *f = fopen(path, "rb");
            if (!f) { printf("file %s -> missing\n", path); continue; }
            fseek(f, 0, SEEK_END);
            long size = ftell(f);
            fseek(f, 0, SEEK_SET);
            Buffer *b = &buffers[bufferCount++];
            strcpy(b->name, name);
            b->kind = 'b';
            b->count = 0;
            b->data = malloc(size + 1);
            fread(b->data, 1, size, f);
            fclose(f);
            continue;
        }
        int quiet = 0;
        if (*word == '!') { quiet = 1; word++; }
        int nonzero = 0;
        if (*word == '~') { nonzero = 1; word++; }
        char target[32] = "";
        if (*word == '$')
        {
            strcpy(target, word + 1);
            word = Token(&cursor); /* = */
            word = Token(&cursor);
        }
        const Signature *s = Find(word);
        if (!s) { printf("%s -> unknown\n", word); continue; }
        int args[16] = {0};
        Buffer *used[16];
        int usedCount = 0, count = 0;
        char *arg;
        while ((arg = Token(&cursor)) != NULL && count < 16)
        {
            size_t n = strlen(arg);
            if (arg > line && arg[-1] == '"') { args[count++] = (int)arg; continue; }
            if (strcmp(arg, "@peak") == 0) { args[count++] = (int)PeakCallback; continue; }
            if (*arg == '$') { int *v = Variable_(arg + 1, 0); args[count++] = v ? *v : 0; continue; }
            if (*arg == '&') { Buffer *b = BufferNamed(arg); used[usedCount++] = b; args[count++] = (int)b->data; continue; }
            if (n > 1 && (arg[n - 1] == 'f') && strncmp(arg, "0x", 2) != 0) { float f = (float)atof(arg); memcpy(&args[count++], &f, 4); continue; }
            args[count++] = (int)strtol(arg, NULL, 0);
        }
        if (count != s->argc) { printf("%s -> argc %d expected %d\n", s->name, count, s->argc); continue; }
        FARPROC f = Export(s);
        int result = 0;
        float fresult = 0;
        for (int r = 0; r < repeat; r++)
        if (s->ret == 'F') fresult = ((FF0)f)();
        else switch (s->argc)
        {
            case 0: result = ((F0)f)(); break;
            case 1: result = ((F1)f)(args[0]); break;
            case 2: result = ((F2)f)(args[0], args[1]); break;
            case 3: result = ((F3)f)(args[0], args[1], args[2]); break;
            case 4: result = ((F4)f)(args[0], args[1], args[2], args[3]); break;
            case 5: result = ((F5)f)(args[0], args[1], args[2], args[3], args[4]); break;
            case 6: result = ((F6)f)(args[0], args[1], args[2], args[3], args[4], args[5]); break;
            case 7: result = ((F7)f)(args[0], args[1], args[2], args[3], args[4], args[5], args[6]); break;
            case 8: result = ((F8)f)(args[0], args[1], args[2], args[3], args[4], args[5], args[6], args[7]); break;
            case 9: result = ((F9)f)(args[0], args[1], args[2], args[3], args[4], args[5], args[6], args[7], args[8]); break;
            case 13: result = ((F13)f)(args[0], args[1], args[2], args[3], args[4], args[5], args[6], args[7], args[8], args[9], args[10], args[11], args[12]); break;
            default: printf("%s -> arity %d not supported\n", s->name, s->argc); break;
        }
        repeat = 1;
        int error = GetError();
        if (*target) *Variable_(target, 1) = result;
        if (quiet) continue;
        printf("%s -> ", s->name);
        switch (s->ret)
        {
            case 'V': printf("void"); break;
            case 'F': printf("%.6g", fresult); break;
            case 'B': printf("%d", (signed char)result); break;
            case 'U': printf("%u", (unsigned)result); break;
            case 'S': if (result) printf("\"%s\"", (const char *)result); else printf("null"); break;
            case 'P': printf(result ? "ptr" : "null"); break;
            default: if (nonzero && result) printf("nz"); else printf("%d", result); break;
        }
        printf(" err=%d", error);
        for (int i = 0; i < usedCount; i++) PrintBuffer(used[i]);
        printf("\n");
        fflush(stdout);
    }
    return 0;
}
