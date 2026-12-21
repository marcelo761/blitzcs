/* Build without a CRT. LINK exports the undecorated name on both architectures. */
int __cdecl BankProbe(const void *input, int input_size, void *output, int output_size)
{
    int flags = 0;
    int value = 0;
    if ((input == 0) != (input_size == 0) || (output == 0) != (output_size == 0))
        return -1;
    if ((input != 0 && input_size != 8) || (output != 0 && output_size != 8 && output_size != 12))
        return -2;
    if (input != 0) {
        flags |= 1;
        value = *(const int *)input;
    }
    if (output != 0) {
        flags |= 2;
        if (input == output)
            flags |= 4;
        ((int *)output)[0] = value + 100;
        ((int *)output)[output_size / sizeof(int) - 1] = value + 200;
    }
    return input_size * 1000 + output_size * 10 + flags;
}
