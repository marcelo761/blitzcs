"""Build-time shaderc compilation. The runtime only consumes SPIR-V."""
import ctypes as c
from pathlib import Path
import sys

import os
if os.name == 'nt':
    # The LunarG Vulkan SDK installer sets VULKAN_SDK; shaderc ships in its Bin folder.
    lib = c.CDLL(str(Path(os.environ['VULKAN_SDK']) / 'Bin' / 'shaderc_shared.dll'))
else:
    lib = c.CDLL('libshaderc_shared.so.1')
def bind(name, result, *args):
    fn = getattr(lib, 'shaderc_' + name)
    fn.restype, fn.argtypes = result, args
    return fn

ptr, string, size = c.c_void_p, c.c_char_p, c.c_size_t
compiler = bind('compiler_initialize', ptr)()
compile_shader = bind('compile_into_spv', ptr, ptr, string, size, c.c_int, string, string, ptr)
with Path(sys.argv[1]).open('w') as output:
    for shader in ['mesh.vert', 'mesh.frag', 'blit.vert', 'blit.frag']:
        source = Path(shader).read_bytes()
        result = compile_shader(compiler, source, len(source), int(shader.endswith('frag')), shader.encode(), b'main', None)
        if not result or bind('result_get_compilation_status', c.c_int, ptr)(result):
            sys.exit(bind('result_get_error_message', string, ptr)(result) if result else shader)
        data = c.string_at(bind('result_get_bytes', ptr, ptr)(result), bind('result_get_length', size, ptr)(result))
        output.write('alignas(4) static const unsigned char ' + shader.replace('.', '_') + '[]={' + ','.join(map(str,data)) + '};\n')
        bind('result_release', None, ptr)(result)
bind('compiler_release', None, ptr)(compiler)
