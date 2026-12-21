const vscode = require("vscode");
const path = require("path");
const fs = require("fs");
const os = require("os");
const { execFile } = require("child_process");
const { buildArgs } = require("./commandArgs");

const BASIC_KEYWORDS = [
  "Print", "End", "Stop", "Function", "End Function", "Type", "End Type", "Field",
  "Global", "Local", "Const", "Dim", "If", "Then", "ElseIf", "Else", "EndIf",
  "For", "To", "Step", "Each", "In", "Next", "While", "Wend", "Repeat", "Until",
  "Forever", "Select", "Case", "Default", "End Select", "Return", "Exit", "Goto",
  "Gosub", "Data", "Read", "Restore", "Include", "New", "Delete", "Insert",
  "Before", "After", "First", "Last", "Handle", "Object", "True", "False", "Null",
  "Pi", "And", "Or", "Xor", "Not", "Mod", "Shl", "Shr", "Sar", "Int", "Float", "Str",
  "CS::"
];

const TYPE_LIST_MEMBERS = [
  { label: "New", detail: "Creates a new instance (New T)" },
  { label: "First", detail: "Returns the first instance (First T)" },
  { label: "Last", detail: "Returns the last instance (Last T)" },
  { label: "After", detail: "Returns the next instance after x (After x)", snippet: "After(${1:x})" },
  { label: "Before", detail: "Returns the previous instance before x (Before x)", snippet: "Before(${1:x})" },
  { label: "Delete", detail: "Deletes instance x (Delete x)", snippet: "Delete(${1:x})" },
  { label: "DeleteEach", detail: "Deletes all instances (Delete Each T)" },
  { label: "Each", detail: "Enumerates all instances (For x.T = Each T)" },
  { label: "Handle", detail: "Returns the integer handle for x (Handle(x))", snippet: "Handle(${1:x})" },
  { label: "Object", detail: "Looks up instance by handle (Object.T(h))", snippet: "Object(${1:h})" }
];

let terminal;
let cachedCatalog = null;
let cachedCatalogPath = null;
let diagnosticCollection;

function getTerminal(cwd) {
  if (!terminal || terminal.exitStatus !== undefined) {
    terminal = vscode.window.createTerminal({ name: "BlitzCS", cwd });
  }
  terminal.show(true);
  return terminal;
}

function getConfig(key, fallback) {
  try {
    const cfg = vscode.workspace && typeof vscode.workspace.getConfiguration === "function"
      ? vscode.workspace.getConfiguration("blitzcs")
      : null;
    if (cfg && typeof cfg.get === "function") {
      return cfg.get(key, fallback);
    }
  } catch (_) {}
  return fallback;
}

function getCli(baseDir = __dirname) {
  const configured = getConfig("cliPath", "");
  if (typeof configured === "string" && configured.trim() && fs.existsSync(configured.trim())) {
    const cliPath = configured.trim();
    return cliPath.toLowerCase().endsWith(".dll")
      ? { command: "dotnet", args: [cliPath] }
      : { command: cliPath, args: [] };
  }
  const exe = path.join(baseDir, "cli", "BlitzCS.CLI.exe");
  if (process.platform === "win32" && fs.existsSync(exe)) {
    return { command: exe, args: [] };
  }
  const dll = path.join(baseDir, "cli", "BlitzCS.CLI.dll");
  return fs.existsSync(dll) ? { command: "dotnet", args: [dll] } : { command: "blitzcs", args: [] };
}

function findBundledCatalog(rendererOverride, baseDir = __dirname) {
  const renderer = String(rendererOverride || getConfig("renderer", "d3d11") || "d3d11").toLowerCase();
  if (renderer === "vulkan") {
    const vk = path.join(baseDir, "cli", "runtime-vulkan", "Win64.json");
    if (fs.existsSync(vk)) return vk;
  }
  const bundled = path.join(baseDir, "cli", "runtime", "Win64.json");
  if (fs.existsSync(bundled)) return bundled;
  try {
    const storeRoot = path.join(os.homedir(), ".dotnet", "tools", ".store", "blitzcs.tool");
    if (fs.existsSync(storeRoot)) {
      const versions = fs.readdirSync(storeRoot);
      for (const ver of versions) {
        const candidate = path.join(storeRoot, ver, "blitzcs.tool", ver, "tools", "net10.0", "any", "runtime", "Win64.json");
        if (fs.existsSync(candidate)) return candidate;
      }
    }
  } catch (_) {}
  return null;
}

function formatCatalogSignature(fn) {
  const params = Array.isArray(fn.parameters) ? fn.parameters : [];
  const defaults = Array.isArray(fn.defaults) ? fn.defaults : [];
  const firstDefault = params.length - defaults.length;
  const formattedParams = params.map((type, idx) => {
    if (idx >= firstDefault && firstDefault >= 0) {
      return `${type} = ${JSON.stringify(defaults[idx - firstDefault])}`;
    }
    return type;
  });
  const ret = fn.returnType || "Void";
  return `${fn.name}(${formattedParams.join(", ")}) -> ${ret}`;
}

function loadCatalogFunctions() {
  const catalogPath = findBundledCatalog();
  if (!catalogPath) return [];
  if (cachedCatalog && cachedCatalogPath === catalogPath) return cachedCatalog;
  try {
    const raw = JSON.parse(fs.readFileSync(catalogPath, "utf8"));
    const funcs = Array.isArray(raw.functions) ? raw.functions : [];
    const seen = new Set();
    const list = [];
    for (const fn of funcs) {
      if (!fn || !fn.name) continue;
      const key = fn.name.toLowerCase();
      if (seen.has(key)) continue;
      seen.add(key);
      list.push({
        name: fn.name,
        parameters: Array.isArray(fn.parameters) ? fn.parameters : [],
        defaults: Array.isArray(fn.defaults) ? fn.defaults : [],
        returnType: fn.returnType || "Void",
        signature: formatCatalogSignature(fn)
      });
    }
    cachedCatalog = list;
    cachedCatalogPath = catalogPath;
    return list;
  } catch (_) {
    return [];
  }
}

function findCsharpBlocks(text) {
  const blocks = [];
  const re = /<\?cs(\s+module(?=\s|$))?([\s\S]*?)(\?>|$)/g;
  let m;
  while ((m = re.exec(text)) !== null) {
    const contentStart = m.index + "<?cs".length + (m[1] ? m[1].length : 0);
    const contentEnd = m.index + m[0].length - (m[3] ? m[3].length : 0);
    blocks.push({
      start: m.index,
      end: m.index + m[0].length,
      contentStart,
      contentEnd,
      content: m[2] || ""
    });
  }
  return blocks;
}

function sanitizeCsharpPreserveLength(src) {
  let out = "";
  let i = 0;
  const len = src.length;
  while (i < len) {
    const ch = src[i];
    const next = src[i + 1];
    // Line comment
    if (ch === "/" && next === "/") {
      out += "  ";
      i += 2;
      while (i < len && src[i] !== "\n" && src[i] !== "\r") {
        out += " ";
        i++;
      }
      continue;
    }
    // Block comment
    if (ch === "/" && next === "*") {
      out += "  ";
      i += 2;
      while (i < len && !(src[i] === "*" && src[i + 1] === "/")) {
        out += (src[i] === "\n" || src[i] === "\r") ? src[i] : " ";
        i++;
      }
      if (i < len) {
        out += "  ";
        i += 2;
      }
      continue;
    }
    // Verbatim string @"..."
    if (ch === "@" && next === "\"") {
      out += "  ";
      i += 2;
      while (i < len) {
        if (src[i] === "\"" && src[i + 1] === "\"") {
          out += "  ";
          i += 2;
          continue;
        }
        if (src[i] === "\"") {
          out += " ";
          i++;
          break;
        }
        out += (src[i] === "\n" || src[i] === "\r") ? src[i] : " ";
        i++;
      }
      continue;
    }
    // Regular or interpolated string "..."
    if (ch === "\"") {
      out += " ";
      i++;
      while (i < len) {
        if (src[i] === "\\" && i + 1 < len) {
          out += (src[i + 1] === "\n" || src[i + 1] === "\r") ? " " + src[i + 1] : "  ";
          i += 2;
          continue;
        }
        if (src[i] === "\"") {
          out += " ";
          i++;
          break;
        }
        out += (src[i] === "\n" || src[i] === "\r") ? src[i] : " ";
        i++;
      }
      continue;
    }
    // Char literal '...'
    if (ch === "'") {
      out += " ";
      i++;
      while (i < len) {
        if (src[i] === "\\" && i + 1 < len) {
          out += "  ";
          i += 2;
          continue;
        }
        if (src[i] === "'") {
          out += " ";
          i++;
          break;
        }
        out += (src[i] === "\n" || src[i] === "\r") ? src[i] : " ";
        i++;
      }
      continue;
    }
    out += ch;
    i++;
  }
  return out;
}

function findMatchingBrace(sanitized, openIndex) {
  let depth = 1;
  let i = openIndex + 1;
  while (i < sanitized.length && depth > 0) {
    const ch = sanitized[i];
    if (ch === "{") depth++;
    else if (ch === "}") depth--;
    i++;
  }
  return depth === 0 ? i - 1 : sanitized.length;
}

function parseClassMembers(origBody, cleanBody, entry) {
  const seenMethods = new Set(entry.methods.map((m) => `${m.name}(${m.params})`));
  const seenMembers = new Set(entry.members.map((m) => m.name));
  const seenNonCallable = new Set(entry.nonCallableMembers.map((m) => m.kind === "method" ? m.name + "(" + m.params + ")" : m.name));

  let depth = 0;
  let memberStart = 0;
  let i = 0;
  while (i < cleanBody.length) {
    const ch = cleanBody[i];
    if (ch === "{") {
      if (depth === 0) {
        const header = origBody.slice(memberStart, i).trim();
        const cleanHeader = cleanBody.slice(memberStart, i).trim();
        processClassMember(header, cleanHeader, true, entry, seenMethods, seenMembers, seenNonCallable);
      }
      depth++;
      i++;
      continue;
    }
    if (ch === "}") {
      depth = Math.max(0, depth - 1);
      if (depth === 0) {
        memberStart = i + 1;
      }
      i++;
      continue;
    }
    if (ch === ";" && depth === 0) {
      const header = origBody.slice(memberStart, i).trim();
      const cleanHeader = cleanBody.slice(memberStart, i).trim();
      processClassMember(header, cleanHeader, false, entry, seenMethods, seenMembers, seenNonCallable);
      memberStart = i + 1;
    }
    i++;
  }

  // Remove any non-callable member whose name matches a callable method or static member
  const callableNames = new Set([
    ...entry.methods.map((m) => m.name),
    ...entry.members.map((m) => m.name)
  ]);
  entry.nonCallableMembers = entry.nonCallableMembers.filter((m) => !m.isStatic || !callableNames.has(m.name));
}

function stripAttributesAndComments(text) {
  let s = text.trim();
  // Remove leading attributes [Foo(...)]
  while (s.startsWith("[")) {
    let bracketDepth = 0;
    let j = 0;
    for (; j < s.length; j++) {
      if (s[j] === "[") bracketDepth++;
      else if (s[j] === "]") {
        bracketDepth--;
        if (bracketDepth === 0) {
          s = s.slice(j + 1).trim();
          break;
        }
      }
    }
    if (bracketDepth !== 0) break;
  }
  return s;
}

function processClassMember(origHeader, cleanHeader, hasBrace, entry, seenMethods, seenMembers, seenNonCallable) {
  const cleaned = stripAttributesAndComments(cleanHeader);
  if (!cleaned) return;
  const origStripped = stripAttributesAndComments(origHeader);

  // Skip nested type declarations
  if (/\b(?:class|struct|record|interface|enum|delegate|event)\b/.test(cleaned)) return;

  // Separate signature from expression body (=>) or field initializer (=)
  const arrowIdx = cleaned.indexOf("=>");
  const eqIdx = (() => {
    let idx = -1;
    let paren = 0;
    for (let k = 0; k < cleaned.length; k++) {
      const c = cleaned[k];
      if (c === "(") paren++;
      else if (c === ")") paren = Math.max(0, paren - 1);
      else if (c === "=" && paren === 0 && cleaned[k + 1] !== "=") {
        idx = k;
        break;
      }
    }
    return idx;
  })();

  let cutIdx = cleaned.length;
  if (arrowIdx >= 0 && (eqIdx < 0 || arrowIdx <= eqIdx)) cutIdx = arrowIdx;
  else if (eqIdx >= 0) cutIdx = eqIdx;

  const sigClean = cleaned.slice(0, cutIdx).trim();
  const sigOrig = origStripped.slice(0, cutIdx).trim();
  if (!sigClean) return;

  // Detect modifiers
  const isPublic = /\bpublic\b/.test(sigClean) || entry.kind === "interface" &&
    !/\b(?:private|protected|internal)\b/.test(sigClean);
  const isStatic = /\bstatic\b/.test(sigClean);
  const isConst = /\bconst\b/.test(sigClean);
  const isAccessible = isPublic || /\binternal\b/.test(sigClean) && !/\bprivate\b/.test(sigClean);
  if (!isAccessible) return;

  // Check if it is a method (has '(' ... ')' at the end of signature)
  const methodMatch = sigOrig.match(/^(.*?)\b([A-Za-z_][A-Za-z0-9_.<>[\]?]*)\s+([A-Za-z_][A-Za-z0-9_]*)(\s*<[^<>]+>)?\s*\(([\s\S]*)\)\s*$/);
  if (methodMatch) {
    const returnType = methodMatch[2].trim();
    const name = methodMatch[3].trim();
    const params = methodMatch[5].trim();
    if (name === entry.name) return; // constructor
    const isGeneric = Boolean(methodMatch[4]);
    if (isPublic && isStatic && !isGeneric) {
      const key = `${name}(${params})`;
      if (!seenMethods.has(key)) {
        seenMethods.add(key);
        entry.methods.push({ returnType, name, params });
      }
    } else if (!seenNonCallable.has(name + "(" + params + ")")) {
      seenNonCallable.add(name + "(" + params + ")");
      entry.nonCallableMembers.push({ kind: "method", type: returnType, name, params, isStatic });
    }
    return;
  }

  // Otherwise check property, field or const: [modifiers] Type Name
  const fieldMatch = sigOrig.match(/^(?:(?:public|private|protected|internal|static|readonly|const|volatile|new|virtual|override|sealed|required|abstract)\s+)*([A-Za-z_][A-Za-z0-9_.<>[\]?]*)\s+([A-Za-z_][A-Za-z0-9_]*)\s*$/);
  if (fieldMatch) {
    const type = fieldMatch[1].trim();
    const name = fieldMatch[2].trim();
    const kind = isConst ? "const" : (hasBrace || arrowIdx >= 0 ? "property" : "field");
    if (isStatic || isConst) {
      if (!seenMembers.has(name)) {
        seenMembers.add(name);
        entry.members.push({ kind, type, name });
      }
    } else if (!seenNonCallable.has(name)) {
      seenNonCallable.add(name);
      entry.nonCallableMembers.push({ kind, type, name, isStatic });
    }
  }
}

function registerNamespacePrefixes(ns, nsSet) {
  if (!ns) return;
  const parts = ns.split(".").filter(Boolean);
  let acc = "";
  for (const part of parts) {
    acc = acc ? `${acc}.${part}` : part;
    nsSet.add(acc);
  }
}

function getOrCreateClassEntry(out, className, ns, kind, modifiers) {
  const fullName = ns ? `${ns}.${className}` : className;
  let entry = out.classes.get(fullName);
  if (!entry) {
    entry = {
      name: className,
      fullName,
      namespace: ns,
      kind,
      isStatic: /\bstatic\b/.test(modifiers),
      isAbstract: /\babstract\b/.test(modifiers),
      bases: new Set(),
      methods: [],
      members: [],
      nonCallableMembers: []
    };
    out.classes.set(fullName, entry);
  }
  registerNamespacePrefixes(ns, out.namespaces);
  return entry;
}

function parseCsharpDeclarations(origSrc, cleanSrc, startIdx, endIdx, currentNs, out) {
  let i = startIdx;
  while (i < endIdx) {
    // Skip whitespace
    if (/\s/.test(cleanSrc[i])) {
      i++;
      continue;
    }
    const rest = cleanSrc.slice(i, endIdx);

    // Match namespace declaration
    const nsMatch = rest.match(/^namespace\s+([A-Za-z_][A-Za-z0-9_.]*)\s*(;|\{)/);
    if (nsMatch) {
      const nsName = nsMatch[1];
      const sep = nsMatch[2];
      const fullNs = currentNs ? `${currentNs}.${nsName}` : nsName;
      registerNamespacePrefixes(fullNs, out.namespaces);
      if (sep === ";") {
        currentNs = fullNs;
        i += nsMatch[0].length;
        continue;
      } else {
        const openBrace = i + nsMatch[0].length - 1;
        const closeBrace = findMatchingBrace(cleanSrc, openBrace);
        parseCsharpDeclarations(origSrc, cleanSrc, openBrace + 1, Math.min(closeBrace, endIdx), fullNs, out);
        i = closeBrace + 1;
        continue;
      }
    }

    // Match class declaration
    const classMatch = rest.match(/^((?:(?:public|internal|private|protected|static|sealed|abstract|partial|unsafe|new)\s+)*)(class|interface)\s+([A-Za-z_][A-Za-z0-9_]*)\b/);
    if (classMatch) {
      const [, modifiers, kind, className] = classMatch;
      const openBrace = cleanSrc.indexOf("{", i + classMatch[0].length);
      if (openBrace < 0 || openBrace >= endIdx) {
        getOrCreateClassEntry(out, className, currentNs, kind, modifiers);
        break;
      }
      const closeBrace = findMatchingBrace(cleanSrc, openBrace);
      const entry = getOrCreateClassEntry(out, className, currentNs, kind, modifiers);
      const header = cleanSrc.slice(i + classMatch[0].length, openBrace).replace(/\([^()]*\)/g, "");
      const bases = header.match(/:\s*([\s\S]*?)(?:\bwhere\b|$)/);
      if (bases) {
        for (const base of bases[1].replace(/<[^<>]*>/g, "").split(",")) {
          if (/^[A-Za-z_][A-Za-z0-9_.]*$/.test(base.trim())) entry.bases.add(base.trim());
        }
      }
      const origBody = origSrc.slice(openBrace + 1, closeBrace);
      const cleanBody = cleanSrc.slice(openBrace + 1, closeBrace);
      parseClassMembers(origBody, cleanBody, entry);
      i = closeBrace + 1;
      continue;
    }

    // Skip over any other brace block so inner code doesn't confuse top-level scan
    if (cleanSrc[i] === "{") {
      const closeBrace = findMatchingBrace(cleanSrc, i);
      i = closeBrace + 1;
      continue;
    }

    // Advance to next potential token boundary
    const nextInteresting = rest.search(/[;{]|(?:\b(?:namespace|class|interface)\b)/);
    if (nextInteresting > 0) i += nextInteresting;
    else i++;
  }
}

function parseSymbolsFromText(text, out) {
  const blocks = findCsharpBlocks(text);
  if (!out.namespaces) out.namespaces = new Set();

  // Declarations inside either spelling of the C# block are available to BASIC.
  for (const block of blocks) {
    const origSrc = block.content;
    const cleanSrc = sanitizeCsharpPreserveLength(origSrc);
    parseCsharpDeclarations(origSrc, cleanSrc, 0, cleanSrc.length, "", out);
  }

  // Strip C# blocks so BASIC regexes only inspect BASIC code
  let basic = "";
  let cursor = 0;
  for (const block of blocks) {
    basic += text.slice(cursor, block.start);
    basic += "\n".repeat((block.content.match(/\n/g) || []).length);
    cursor = block.end;
  }
  basic += text.slice(cursor);

  const lines = basic.split(/\r?\n/);
  let currentType = null;
  for (const rawLine of lines) {
    const semi = rawLine.indexOf(";");
    const line = (semi >= 0 ? rawLine.slice(0, semi) : rawLine).trim();
    if (!line) continue;

    let m;
    if ((m = line.match(/^Type\s+([A-Za-z_][A-Za-z0-9_]*)/i))) {
      currentType = m[1];
      if (!out.types.has(currentType)) out.types.set(currentType, []);
      continue;
    }
    if (/^End\s+Type\b/i.test(line)) {
      currentType = null;
      continue;
    }
    if (currentType && (m = line.match(/^Field\s+(.+)/i))) {
      const fields = out.types.get(currentType);
      for (const part of m[1].split(",")) {
        const fm = part.trim().match(/^([A-Za-z_][A-Za-z0-9_]*)[%#$]?/);
        if (fm && !fields.includes(fm[1])) fields.push(fm[1]);
      }
      continue;
    }
    if ((m = line.match(/^Function\s+([A-Za-z_][A-Za-z0-9_]*)([%#$]?)\s*\(([^)]*)\)/i))) {
      const fn = {
        name: m[1],
        lowerName: m[1].toLowerCase(),
        sigil: m[2] || "",
        params: m[3].trim()
      };
      if (!out.functions.some((f) => f.lowerName === fn.lowerName)) {
        out.functions.push(fn);
      }
      continue;
    }
    if ((m = line.match(/^(Global|Local|Const|Dim)\s+(.+)/i))) {
      const kind = m[1].toLowerCase();
      for (const part of m[2].split(",")) {
        const vm = part.trim().match(/^([A-Za-z_][A-Za-z0-9_]*)([%#$]?)(?:\.cs::([A-Za-z_][A-Za-z0-9_.]*))?/i);
        if (!vm) continue;
        const name = vm[1];
        const lowerName = name.toLowerCase();
        if (!out.variables.some((v) => v.lowerName === lowerName)) {
          out.variables.push({
            name,
            lowerName,
            sigil: vm[2] || "",
            managedType: vm[3],
            isGlobal: kind === "global",
            isDim: kind === "dim",
            kind
          });
        }
      }
    }
  }
}

function analyzeDocument(document) {
  const text = document.getText();
  const blocks = findCsharpBlocks(text);
  const symbols = {
    blocks,
    classes: new Map(),
    namespaces: new Set(),
    functions: [],
    variables: [],
    types: new Map()
  };
  parseSymbolsFromText(text, symbols);

  // Shallow Include "..." scan for sibling files
  try {
    const dir = path.dirname(document.fileName);
    const incRe = /^\s*Include\s+"([^"]+)"/gim;
    let im;
    let count = 0;
    while ((im = incRe.exec(text)) !== null && count < 32) {
      const incPath = path.resolve(dir, im[1]);
      if (incPath !== document.fileName && fs.existsSync(incPath)) {
        parseSymbolsFromText(fs.readFileSync(incPath, "utf8"), symbols);
        count++;
      }
    }
  } catch (_) {}

  return symbols;
}

function isInsideCsharp(blocks, offset) {
  for (const b of blocks) {
    if (offset >= b.contentStart && offset <= b.contentEnd) return b;
  }
  return null;
}

function isInBasicCommentOrString(linePrefix) {
  let inString = false;
  for (let i = 0; i < linePrefix.length; i++) {
    const ch = linePrefix[i];
    if (ch === "\"") {
      inString = !inString;
    } else if (ch === ";" && !inString) {
      return true;
    }
  }
  return inString;
}

function findClassEntry(classesMap, qualifiedName) {
  if (classesMap.has(qualifiedName)) return classesMap.get(qualifiedName);
  const lower = qualifiedName.toLowerCase();
  for (const [k, v] of classesMap.entries()) {
    if (k.toLowerCase() === lower) return v;
  }
  return null;
}

function findManagedType(symbols, typeName, namespace = "") {
  const name = typeName.split("<")[0];
  return symbols.classes.get(name) || symbols.classes.get(namespace ? namespace + "." + name : name);
}

function getInstanceMembers(symbols, cls, visited = new Set(), members = new Map()) {
  if (!cls || visited.has(cls.fullName)) return members;
  visited.add(cls.fullName);
  for (const member of cls.nonCallableMembers) {
    if (!member.isStatic && !members.has(member.name)) members.set(member.name, { ...member, owner: cls.fullName });
  }
  for (const base of cls.bases) {
    getInstanceMembers(symbols, findManagedType(symbols, base, cls.namespace), visited, members);
  }
  return members;
}

function getInstanceContext(line, symbols) {
  const match = line.match(/\bcs::\s*\(\s*([A-Za-z_][A-Za-z0-9_]*)\s*\)\s*((?:\.\s*[A-Za-z_][A-Za-z0-9_]*(?:\([^()]*\))?)*)\.\s*([A-Za-z0-9_]*)$/i);
  if (!match) return null;
  const variable = symbols.variables.find((v) => v.lowerName === match[1].toLowerCase());
  let cls = variable?.managedType ? findManagedType(symbols, variable.managedType) : null;
  let members = getInstanceMembers(symbols, cls);
  for (const segment of match[2].matchAll(/\.\s*([A-Za-z_][A-Za-z0-9_]*)(\([^()]*\))?/g)) {
    const member = members.get(segment[1]);
    cls = member && (member.kind === "method") === Boolean(segment[2])
      ? findManagedType(symbols, member.type, cls.namespace) : null;
    members = getInstanceMembers(symbols, cls);
  }
  return members;
}

function instanceSignature(member) {
  return member.type + " " + member.owner + "." + member.name +
    (member.kind === "method" ? "(" + member.params + ")" : "");
}

function getCompletionItems(vscodeApi, document, position) {
  const offset = document.offsetAt(position);
  const symbols = analyzeDocument(document);
  const linePrefix = document.lineAt(position).text.slice(0, position.character);
  const csharpBlock = isInsideCsharp(symbols.blocks, offset);

  if (csharpBlock) {
    // Inside <?cs ... ?> or <?cs module ... ?>
    let m;
    if ((m = linePrefix.match(/\bBB\.Types\.([A-Za-z_][A-Za-z0-9_]*)\.[A-Za-z0-9_@]*$/))) {
      const target = m[1].toLowerCase();
      const items = [];
      for (const member of TYPE_LIST_MEMBERS) {
        const item = new vscodeApi.CompletionItem(member.label, vscodeApi.CompletionItemKind.Method);
        item.detail = member.detail;
        if (member.snippet) item.insertText = new vscodeApi.SnippetString(member.snippet);
        items.push(item);
      }
      for (const [typeName, fields] of symbols.types.entries()) {
        if (typeName.toLowerCase() === target) {
          for (const field of fields) {
            const item = new vscodeApi.CompletionItem("@" + field.toLowerCase(), vscodeApi.CompletionItemKind.Field);
            item.detail = `Field ${field} of Type ${typeName}`;
            items.push(item);
          }
        }
      }
      return items;
    }
    if (/\bBB\.Types\.[A-Za-z0-9_]*$/.test(linePrefix)) {
      const items = [];
      for (const typeName of symbols.types.keys()) {
        const item = new vscodeApi.CompletionItem(typeName.toLowerCase(), vscodeApi.CompletionItemKind.Class);
        item.detail = `BASIC Type ${typeName}`;
        items.push(item);
      }
      return items;
    }
    if (/\bBB\.Arrays\.[A-Za-z0-9_]*$/.test(linePrefix)) {
      return symbols.variables
        .filter((v) => v.isDim)
        .map((v) => {
          const item = new vscodeApi.CompletionItem(v.lowerName, vscodeApi.CompletionItemKind.Variable);
          item.detail = `BASIC Dim ${v.name}`;
          return item;
        });
    }
    if (/\bBB\.[A-Za-z0-9_]*$/.test(linePrefix)) {
      const items = [
        new vscodeApi.CompletionItem("Types", vscodeApi.CompletionItemKind.Module),
        new vscodeApi.CompletionItem("Arrays", vscodeApi.CompletionItemKind.Module)
      ];
      for (const v of symbols.variables) {
        if (!v.isGlobal) continue;
        const item = new vscodeApi.CompletionItem(v.lowerName, vscodeApi.CompletionItemKind.Variable);
        item.detail = `Global ${v.name}${v.sigil}`;
        items.push(item);
      }
      for (const fn of symbols.functions) {
        const item = new vscodeApi.CompletionItem(fn.lowerName, vscodeApi.CompletionItemKind.Function);
        item.detail = `Function ${fn.name}${fn.sigil}(${fn.params})`;
        items.push(item);
      }
      return items;
    }
    return undefined;
  }

  // Inside BASIC code: ignore comments and string literals
  if (isInBasicCommentOrString(linePrefix)) {
    return undefined;
  }

  const instance = getInstanceContext(linePrefix, symbols);
  if (instance) {
    return Array.from(instance.values(), (member) => {
      const kind = member.kind === "method" ? vscodeApi.CompletionItemKind.Method
        : member.kind === "property" ? vscodeApi.CompletionItemKind.Property : vscodeApi.CompletionItemKind.Field;
      const item = new vscodeApi.CompletionItem(member.name, kind);
      item.detail = instanceSignature(member);
      if (member.kind === "method") {
        item.insertText = new vscodeApi.SnippetString(member.name + (member.params ? "($0)" : "()"));
      }
      return item;
    });
  }

  const receiver = linePrefix.match(/\bcs::\s*\(\s*([A-Za-z0-9_]*)$/i);
  if (receiver) {
    return symbols.variables.filter((v) => v.managedType).map((v) => {
      const item = new vscodeApi.CompletionItem(v.name, vscodeApi.CompletionItemKind.Variable);
      item.detail = v.managedType;
      return item;
    });
  }

  const typeOnly = /(?:\.cs::|\bcs::\s+new\s+|\bcs::new\s+|\bcs::cast\s*\(\s*)[A-Za-z0-9_.]*$/i.test(linePrefix);
  const constructing = /\bcs::\s*new\s+[A-Za-z0-9_.]*$/i.test(linePrefix);
  const canSuggestType = (cls) => !typeOnly || !cls.isStatic &&
    (!constructing || cls.kind === "class" && !cls.isAbstract);
  let m;
  if ((m = linePrefix.match(/\bcs::(?:\s*new\s+|cast\s*\(\s*|\s*)([A-Za-z_][A-Za-z0-9_.]*)\.[A-Za-z0-9_]*$/i))) {
    const prefix = m[1];
    const prefixLower = prefix.toLowerCase();
    const items = [];
    const seenNs = new Set();

    // Exact match namespace first, then case-insensitive fallback
    let matchedPrefix = prefix;
    const hasExactNsOrClass = Array.from(symbols.namespaces).some((ns) => ns === prefix) ||
      Array.from(symbols.classes.values()).some((cls) => cls.namespace === prefix);
    if (!hasExactNsOrClass) {
      for (const ns of symbols.namespaces) {
        if (ns.toLowerCase() === prefixLower) {
          matchedPrefix = ns;
          break;
        }
      }
    }
    const matchedPrefixLower = matchedPrefix.toLowerCase();

    // Child namespaces
    for (const ns of symbols.namespaces) {
      if (ns.toLowerCase().startsWith(matchedPrefixLower + ".")) {
        const rest = ns.slice(matchedPrefix.length + 1);
        const seg = rest.split(".")[0];
        if (seg && !seenNs.has(seg)) {
          seenNs.add(seg);
          const item = new vscodeApi.CompletionItem(seg, vscodeApi.CompletionItemKind.Module);
          item.detail = `C# namespace ${matchedPrefix}.${seg}`;
          item.sortText = "0_" + seg;
          items.push(item);
        }
      }
    }

    // Child classes in this namespace
    for (const cls of symbols.classes.values()) {
      if (canSuggestType(cls) && cls.namespace && cls.namespace.toLowerCase() === matchedPrefixLower) {
        const item = new vscodeApi.CompletionItem(cls.name, vscodeApi.CompletionItemKind.Class);
        item.detail = `C# type ${cls.fullName}`;
        item.sortText = "0_" + cls.name;
        items.push(item);
      }
    }

    // Class members (if prefix names a class)
    const cls = findClassEntry(symbols.classes, prefix);
    if (cls && !typeOnly) {
      for (const method of cls.methods) {
        const item = new vscodeApi.CompletionItem(method.name, vscodeApi.CompletionItemKind.Method);
        item.detail = `${method.returnType} ${cls.fullName}.${method.name}(${method.params})`;
        item.insertText = new vscodeApi.SnippetString(
          method.params ? `${method.name}($0)` : `${method.name}()`
        );
        item.sortText = "0_" + method.name;
        items.push(item);
      }
      for (const mem of cls.members) {
        const kind = mem.kind === "const"
          ? vscodeApi.CompletionItemKind.Constant
          : mem.kind === "property"
            ? (vscodeApi.CompletionItemKind.Property || vscodeApi.CompletionItemKind.Field)
            : vscodeApi.CompletionItemKind.Field;
        const item = new vscodeApi.CompletionItem(mem.name, kind);
        const mod = mem.kind === "const" ? "public const" : "public static";
        item.detail = `${mod} ${mem.type} ${cls.fullName}.${mem.name}`;
        item.sortText = "0_" + mem.name;
        items.push(item);
      }
      for (const mem of cls.nonCallableMembers) {
        const kind = mem.kind === "method" ? vscodeApi.CompletionItemKind.Method : vscodeApi.CompletionItemKind.Field;
        const item = new vscodeApi.CompletionItem(mem.name, kind);
        item.detail = mem.isStatic ? "Verifique a assinatura admitida pela ponte estática."
          : "Membro de instância. Use CS::(objeto)." + mem.name;
        item.sortText = "1_" + mem.name;
        items.push(item);
      }
    }

    // Always return items (even if empty) so we never fall through to the 867 catalog commands
    return items;
  }

  // Case 2: cs::partial (case-insensitive)
  if (/\bcs::(?:\s*new\s+|cast\s*\(\s*|\s*)[A-Za-z0-9_]*$/i.test(linePrefix)) {
    const items = [];
    if (!typeOnly) {
      for (const [label, snippet] of [["New", "New ${1:Tipo}($0)"], ["Cast", "Cast(${1:Tipo}, ${2:objeto})"], ["(objeto).Membro", "(${1:objeto}).$0"]]) {
        const item = new vscodeApi.CompletionItem(label, vscodeApi.CompletionItemKind.Snippet);
        item.insertText = new vscodeApi.SnippetString(snippet);
        items.push(item);
      }
    }
    const seenTopNs = new Set();
    for (const ns of symbols.namespaces) {
      const top = ns.split(".")[0];
      if (top && !seenTopNs.has(top)) {
        seenTopNs.add(top);
        const item = new vscodeApi.CompletionItem(top, vscodeApi.CompletionItemKind.Module);
        item.detail = `C# namespace ${top}`;
        item.sortText = "0_" + top;
        items.push(item);
      }
    }
    for (const cls of symbols.classes.values()) {
      if (cls.namespace || !canSuggestType(cls)) continue;
      const item = new vscodeApi.CompletionItem(cls.name, vscodeApi.CompletionItemKind.Class);
      item.detail = `C# type ${cls.name}`;
      item.sortText = "0_" + cls.name;
      items.push(item);
    }
    // Always return items (never fall through to the 867 catalog commands)
    return items;
  }

  // Case 3: Bare ':' (e.g. cs: before second ':' or statement separator ':')
  if (/:$/.test(linePrefix)) {
    return undefined;
  }

  // Case 4: obj\partial (Type field access)
  if (/[A-Za-z_][A-Za-z0-9_]*\\[A-Za-z0-9_]*$/.test(linePrefix)) {
    const items = [];
    const seen = new Set();
    for (const [typeName, fields] of symbols.types.entries()) {
      for (const field of fields) {
        const key = field.toLowerCase();
        if (seen.has(key)) continue;
        seen.add(key);
        const item = new vscodeApi.CompletionItem(field, vscodeApi.CompletionItemKind.Field);
        item.detail = `Field of Type ${typeName}`;
        item.sortText = "0_" + field.toLowerCase();
        items.push(item);
      }
    }
    return items;
  }

  // Case 5: ident.partial (BASIC Type annotation like Local p.Player or Object.Player)
  if (/[A-Za-z_][A-Za-z0-9_]*\.[A-Za-z0-9_]*$/.test(linePrefix)) {
    if (symbols.types.size === 0) return undefined;
    const items = [];
    for (const typeName of symbols.types.keys()) {
      const item = new vscodeApi.CompletionItem(typeName, vscodeApi.CompletionItemKind.Struct);
      item.detail = `Type ${typeName}`;
      item.sortText = "0_" + typeName.toLowerCase();
      items.push(item);
    }
    return items;
  }

  // Case 6: General BASIC completions: user symbols (0_) > keywords (1_) > 867 catalog (2_)
  const items = [];
  for (const v of symbols.variables) {
    const item = new vscodeApi.CompletionItem(v.name, vscodeApi.CompletionItemKind.Variable);
    item.detail = `${v.kind} ${v.name}${v.sigil}`;
    item.sortText = "0_" + v.lowerName;
    items.push(item);
  }
  for (const fn of symbols.functions) {
    const item = new vscodeApi.CompletionItem(fn.name, vscodeApi.CompletionItemKind.Function);
    item.detail = `Function ${fn.name}${fn.sigil}(${fn.params})`;
    item.sortText = "0_" + fn.lowerName;
    items.push(item);
  }
  for (const typeName of symbols.types.keys()) {
    const item = new vscodeApi.CompletionItem(typeName, vscodeApi.CompletionItemKind.Struct);
    item.detail = `Type ${typeName}`;
    item.sortText = "0_" + typeName.toLowerCase();
    items.push(item);
  }
  for (const kw of BASIC_KEYWORDS) {
    const item = new vscodeApi.CompletionItem(kw, vscodeApi.CompletionItemKind.Keyword);
    item.sortText = "1_" + kw.toLowerCase();
    items.push(item);
  }
  for (const fn of loadCatalogFunctions()) {
    const item = new vscodeApi.CompletionItem(fn.name, vscodeApi.CompletionItemKind.Function);
    item.detail = fn.signature;
    item.sortText = "2_" + fn.name.toLowerCase();
    items.push(item);
  }
  return items;
}

function createCompletionProvider() {
  return vscode.languages.registerCompletionItemProvider(
    { language: "blitzcs" },
    {
      provideCompletionItems(document, position) {
        return getCompletionItems(vscode, document, position);
      }
    },
    ".", ":", "\\"
  );
}

function createHoverProvider() {
  return vscode.languages.registerHoverProvider(
    { language: "blitzcs" },
    {
      provideHover(document, position) {
        const range = document.getWordRangeAtPosition(position, /cs::[A-Za-z_][A-Za-z0-9_.]*|[A-Za-z_][A-Za-z0-9_]*/i);
        if (!range) return null;
        const word = document.getText(range);
        const symbols = analyzeDocument(document);
        const line = document.lineAt(position).text;
        const instance = getInstanceContext(line.slice(0, range.end.character), symbols)?.get(word);
        if (instance) return new vscode.Hover(new vscode.MarkdownString(instanceSignature(instance)));

        if (/^cs::/i.test(word)) {
          const qualified = word.slice(4);
          // Exact or case-insensitive class match
          const directClass = findClassEntry(symbols.classes, qualified);
          if (directClass) {
            return new vscode.Hover(
              new vscode.MarkdownString(`C# ${directClass.kind} \`${directClass.fullName}\``)
            );
          }
          // Class.Method (including Namespace.Class.Method)
          const lastDot = qualified.lastIndexOf(".");
          if (lastDot > 0) {
            const className = qualified.slice(0, lastDot);
            const memberName = qualified.slice(lastDot + 1);
            const cls = findClassEntry(symbols.classes, className);
            if (cls) {
              const method = cls.methods.find((m) => m.name === memberName);
              if (method) {
                return new vscode.Hover(
                  new vscode.MarkdownString(`\`\`\`csharp\npublic static ${method.returnType} ${cls.fullName}.${method.name}(${method.params})\n\`\`\``)
                );
              }
              const mem = cls.members.find((m) => m.name === memberName);
              if (mem) {
                const mod = mem.kind === "const" ? "public const" : "public static";
                return new vscode.Hover(
                  new vscode.MarkdownString(`\`\`\`csharp\n${mod} ${mem.type} ${cls.fullName}.${mem.name}\n\`\`\``)
                );
              }
              const nonCall = cls.nonCallableMembers.find((m) => m.name === memberName);
              if (nonCall) {
                return new vscode.Hover(
                  new vscode.MarkdownString(nonCall.isStatic ? "Verifique a assinatura admitida pela ponte estática."
                    : "Membro de instância. Use CS::(objeto)." + nonCall.name)
                );
              }
            }
          }
          return null;
        }

        const lower = word.toLowerCase();
        const userFn = symbols.functions.find((f) => f.lowerName === lower);
        if (userFn) {
          return new vscode.Hover(
            new vscode.MarkdownString(`\`\`\`blitzbasic\nFunction ${userFn.name}${userFn.sigil}(${userFn.params})\n\`\`\``)
          );
        }

        for (const [typeName, fields] of symbols.types.entries()) {
          if (typeName.toLowerCase() === lower) {
            return new vscode.Hover(
              new vscode.MarkdownString(`\`\`\`blitzbasic\nType ${typeName}\n  Field ${fields.join(", ")}\nEnd Type\n\`\`\``)
            );
          }
        }

        const catalogFn = loadCatalogFunctions().find((f) => f.name.toLowerCase() === lower);
        if (catalogFn) {
          return new vscode.Hover(
            new vscode.MarkdownString(`\`\`\`blitzbasic\n${catalogFn.signature}\n\`\`\``)
          );
        }
        return null;
      }
    }
  );
}

const loggedDiagnosticErrors = new Map();

function refreshDiagnostics(document) {
  if (!diagnosticCollection || !document || document.languageId !== "blitzcs") return;
  if (!document.fileName.toLowerCase().endsWith(".bb")) return;

  const docKey = document.uri.toString();
  diagnosticCollection.delete(document.uri);

  if (document.isDirty || !fs.existsSync(document.fileName)) return;
  const target = getConfig("target", "auto");
  const renderer = getConfig("renderer", "d3d11");
  const built = buildArgs(
    "check-semantics",
    document.fileName,
    { target, layout: "singleFile", subsystem: "console", renderer },
    __dirname
  );
  if (built.error) {
    if (loggedDiagnosticErrors.get(docKey) !== built.error) {
      loggedDiagnosticErrors.set(docKey, built.error);
      console.error(built.error);
    }
    return;
  }
  loggedDiagnosticErrors.delete(docKey);

  const cwd = path.dirname(document.fileName);
  const version = document.version;
  const cli = getCli();
  execFile(cli.command, [...cli.args, ...built.args], { cwd, timeout: 10000 }, (_err, stdout, stderr) => {
    const combined = `${stdout || ""}\n${stderr || ""}`;
    if (document.isDirty || document.version !== version) return;
    const parsed = [];
    const re = /^(.+?)\((\d+),(\d+)\):\s*(.+)$/gm;
    let m;
    while ((m = re.exec(combined)) !== null) {
      const diagFile = path.resolve(cwd, m[1].trim());
      if (diagFile.toLowerCase() !== path.resolve(document.fileName).toLowerCase()) continue;
      const line = Math.max(0, parseInt(m[2], 10) - 1);
      const col = Math.max(0, parseInt(m[3], 10) - 1);
      const msg = m[4].trim();
      const d = new vscode.Diagnostic(
        new vscode.Range(line, col, line, col + 1),
        msg,
        vscode.DiagnosticSeverity.Error
      );
      d.source = "blitzcs";
      parsed.push(d);
    }
    diagnosticCollection.set(document.uri, parsed);
  });
}

async function getActiveBbFile() {
  const editor = vscode.window.activeTextEditor;
  if (!editor) {
    vscode.window.showWarningMessage("BlitzCS: Open a .bb file first.");
    return null;
  }
  const file = editor.document.fileName;
  if (!file.toLowerCase().endsWith(".bb")) {
    vscode.window.showWarningMessage("BlitzCS: Active file is not a .bb file.");
    return null;
  }
  if (editor.document.isDirty) {
    await editor.document.save();
  }
  return file;
}

const LAST_BUILD_TARGET_KEY = "blitzcs.lastBuildTarget";
const LAST_BUILD_LAYOUT_KEY = "blitzcs.lastBuildLayout";
const LAST_BUILD_SUBSYSTEM_KEY = "blitzcs.lastBuildSubsystem";

const BUILD_TARGET_OPTIONS = [
  { value: "auto", label: "Auto", description: "Win32 if userlibs are x86, else Win64" },
  { value: "win32", label: "Win32", description: "Windows x86 (32-bit)" },
  { value: "win64", label: "Win64", description: "Windows x64 (64-bit)" }
];

const BUILD_LAYOUT_OPTIONS = [
  { value: "singleFile", label: "Single File", description: "Self-contained single .exe" },
  { value: "folder", label: "Folder", description: "Executable with runtime/ directory" }
];

const BUILD_SUBSYSTEM_OPTIONS = [
  { value: "console", label: "Console", description: "Console window enabled" },
  { value: "gui", label: "GUI", description: "Windowed application (--gui)" }
];

function resolveLastChoice(globalState, stateKey, settingKey, allowedValues, fallback) {
  const stored = globalState && typeof globalState.get === "function"
    ? globalState.get(stateKey)
    : undefined;
  if (typeof stored === "string" && allowedValues.includes(stored)) {
    return { value: stored, source: "lastUsed" };
  }
  const configured = getConfig(settingKey, fallback);
  if (typeof configured === "string" && allowedValues.includes(configured)) {
    return { value: configured, source: "setting" };
  }
  return { value: fallback, source: "default" };
}

function buildQuickPickItems(options, choice) {
  const selectedValue = typeof choice === "object" && choice !== null ? choice.value : choice;
  const source = typeof choice === "object" && choice !== null ? choice.source : "default";
  const suffix = source === "lastUsed" ? " (last used)" : source === "setting" ? " (setting)" : "";
  const ordered = [
    ...options.filter((opt) => opt.value === selectedValue),
    ...options.filter((opt) => opt.value !== selectedValue)
  ];
  return ordered.map((opt) => ({
    label: opt.label,
    description: opt.value === selectedValue ? `${opt.description}${suffix}` : opt.description,
    value: opt.value
  }));
}

async function runWithTarget(target) {
  const file = await getActiveBbFile();
  if (!file) return;
  const renderer = getConfig("renderer", "d3d11");
  const built = buildArgs(
    "run",
    file,
    { target, layout: "singleFile", subsystem: "console", renderer },
    __dirname
  );
  if (built.error) {
    vscode.window.showErrorMessage(built.error);
    return;
  }
  runCommandInTerminal(file, built.args);
}

function runCommandInTerminal(file, args) {
  const dir = path.dirname(file);
  const term = getTerminal(dir);
  const cli = getCli();
  const quote = (value) => "'" + value.replace(/'/g, "''") + "'";
  const invocation = [cli.command, ...cli.args, ...args].map(quote).join(" ");
  term.sendText("Set-Location -LiteralPath " + quote(dir) + "; & " + invocation);
}

function activate(context) {
  diagnosticCollection = vscode.languages.createDiagnosticCollection("blitzcs");
  context.subscriptions.push(
    diagnosticCollection,
    createCompletionProvider(),
    createHoverProvider(),
    vscode.workspace.onDidOpenTextDocument(refreshDiagnostics),
    vscode.workspace.onDidSaveTextDocument(refreshDiagnostics),
    vscode.workspace.onDidChangeTextDocument((e) => {
      if (e.document && e.document.languageId === "blitzcs") {
        diagnosticCollection.delete(e.document.uri);
      }
    }),
    vscode.workspace.onDidCloseTextDocument((doc) => {
      diagnosticCollection.delete(doc.uri);
      loggedDiagnosticErrors.delete(doc.uri.toString());
    }),

    vscode.commands.registerCommand("blitzcs.run", async () => {
      await runWithTarget(getConfig("target", "auto"));
    }),

    vscode.commands.registerCommand("blitzcs.runAuto", async () => {
      await runWithTarget("auto");
    }),

    vscode.commands.registerCommand("blitzcs.runWin32", async () => {
      await runWithTarget("win32");
    }),

    vscode.commands.registerCommand("blitzcs.runWin64", async () => {
      await runWithTarget("win64");
    }),

    vscode.commands.registerCommand("blitzcs.build", async () => {
      const file = await getActiveBbFile();
      if (!file) return;

      const defaultTarget = resolveLastChoice(
        context.globalState,
        LAST_BUILD_TARGET_KEY,
        "target",
        BUILD_TARGET_OPTIONS.map((o) => o.value),
        "auto"
      );
      const pickedTarget = await vscode.window.showQuickPick(
        buildQuickPickItems(BUILD_TARGET_OPTIONS, defaultTarget),
        { placeHolder: "Select target architecture" }
      );
      if (!pickedTarget) return;

      const defaultLayout = resolveLastChoice(
        context.globalState,
        LAST_BUILD_LAYOUT_KEY,
        "packageLayout",
        BUILD_LAYOUT_OPTIONS.map((o) => o.value),
        "singleFile"
      );
      const pickedLayout = await vscode.window.showQuickPick(
        buildQuickPickItems(BUILD_LAYOUT_OPTIONS, defaultLayout),
        { placeHolder: "Select package layout" }
      );
      if (!pickedLayout) return;

      const defaultSubsystem = resolveLastChoice(
        context.globalState,
        LAST_BUILD_SUBSYSTEM_KEY,
        "subsystem",
        BUILD_SUBSYSTEM_OPTIONS.map((o) => o.value),
        "console"
      );
      const pickedSubsystem = await vscode.window.showQuickPick(
        buildQuickPickItems(BUILD_SUBSYSTEM_OPTIONS, defaultSubsystem),
        { placeHolder: "Select application subsystem" }
      );
      if (!pickedSubsystem) return;

      const renderer = getConfig("renderer", "d3d11");
      const built = buildArgs(
        "build",
        file,
        {
          target: pickedTarget.value,
          layout: pickedLayout.value,
          subsystem: pickedSubsystem.value,
          renderer
        },
        __dirname
      );
      if (built.error) {
        vscode.window.showErrorMessage(built.error);
        return;
      }

      if (context.globalState && typeof context.globalState.update === "function") {
        await context.globalState.update(LAST_BUILD_TARGET_KEY, pickedTarget.value);
        await context.globalState.update(LAST_BUILD_LAYOUT_KEY, pickedLayout.value);
        await context.globalState.update(LAST_BUILD_SUBSYSTEM_KEY, pickedSubsystem.value);
      }

      runCommandInTerminal(file, built.args);
    }),

    vscode.commands.registerCommand("blitzcs.checkSemantics", async () => {
      const file = await getActiveBbFile();
      if (!file) return;
      const renderer = getConfig("renderer", "d3d11");
      const target = getConfig("target", "auto");
      const built = buildArgs(
        "check-semantics",
        file,
        { target, layout: "singleFile", subsystem: "console", renderer },
        __dirname
      );
      if (built.error) {
        vscode.window.showErrorMessage(built.error);
        return;
      }
      runCommandInTerminal(file, built.args);
    }),

    vscode.commands.registerCommand("blitzcs.newHybridProject", async () => {
      const folders = vscode.workspace.workspaceFolders;
      let targetDir = folders && folders.length > 0 ? folders[0].uri.fsPath : null;
      const picked = await vscode.window.showOpenDialog({
        canSelectFolders: true,
        canSelectFiles: false,
        canSelectMany: false,
        openLabel: "Create BlitzCS Project Here",
        defaultUri: targetDir ? vscode.Uri.file(targetDir) : undefined
      });
      if (!picked || picked.length === 0) return;
      targetDir = picked[0].fsPath;
      const mainPath = path.join(targetDir, "Main.bb");
      if (!fs.existsSync(mainPath)) {
        const template = [
          "; BlitzCS hybrid project: BlitzBasic + embedded C# in one assembly",
          "Global total% = 0",
          "",
          "<?cs",
          "",
          "public static class GameBridge",
          "{",
          "    public static int Compute(int a, int b)",
          "    {",
          "        return BB.combine(a, b) + 1;",
          "    }",
          "}",
          "?>",
          "",
          "total = CS::GameBridge.Compute(19, 22)",
          "<?cs",
          "Console.WriteLine($\"[C#] Running on .NET {Environment.Version}\");",
          "?>",
          "Print \"Answer = \" + total",
          "End",
          "",
          "Function Combine%(a%, b%)",
          "    Return a + b",
          "End Function",
          ""
        ].join("\r\n");
        fs.writeFileSync(mainPath, template, "utf8");
      }
      const doc = await vscode.workspace.openTextDocument(mainPath);
      await vscode.window.showTextDocument(doc);
      vscode.window.showInformationMessage("BlitzCS: Ready! Press Ctrl+Alt+R to run or Ctrl+Alt+B to build .exe.");
    })
  );

  for (const doc of vscode.workspace.textDocuments) refreshDiagnostics(doc);
}

function deactivate() {
  loggedDiagnosticErrors.clear();
  if (diagnosticCollection) {
    diagnosticCollection.dispose();
    diagnosticCollection = undefined;
  }
  if (terminal) {
    terminal.dispose();
    terminal = undefined;
  }
}

module.exports = {
  activate,
  deactivate,
  _internals: {
    getCli,
    findBundledCatalog,
    loadCatalogFunctions,
    findCsharpBlocks,
    parseSymbolsFromText,
    isInBasicCommentOrString,
    getCompletionItems
  }
};
