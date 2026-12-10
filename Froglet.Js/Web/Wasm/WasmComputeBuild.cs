using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Js.Web.Wasm;

/// <summary>
/// The <c>@compute</c> functions of a web build compiled to WebAssembly (Docs/froglet/compute.md): each one, and the
/// functions it calls, becomes C (<see cref="WasmCEmitter"/>), clang compiles that C for wasm32 with no C library
/// (<see cref="WasmToolchain"/>), and the module embeds the result with a bridge that rebinds each function's
/// JavaScript name to its WebAssembly export once the instance exists. The JavaScript function stays: it runs until
/// the instance is ready, when WebAssembly is missing, for an Int argument beyond 2^53 (a BigInt), and again for any
/// call the WebAssembly traps on, so that every failure is the one the virtual machine reports.
/// </summary>
internal static class WasmComputeBuild
{
    /// <summary>
    /// The std.math natives WebAssembly has no instruction for: imported from the browser's Math, the very functions
    /// the JavaScript build calls (JsFunctionEmitter.EmitNative), so both give the same bits. round and pow are the
    /// runtime's $rn and $pw, C's semantics where Math differs.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (int Arguments, string Js)> MathImports =
        new Dictionary<string, (int, string)>(StringComparer.Ordinal)
        {
            ["sin"] = (1, "Math.sin"),
            ["cos"] = (1, "Math.cos"),
            ["tan"] = (1, "Math.tan"),
            ["atan2"] = (2, "Math.atan2"),
            ["exp"] = (1, "Math.exp"),
            ["log"] = (1, "Math.log"),
            ["log10"] = (1, "Math.log10"),
            ["hypot"] = (2, "Math.hypot"),
            ["pow"] = (2, "(x,y)=>x===1||x===-1&&(y===Infinity||y===-Infinity)?1:Math.pow(x,y)"),
            ["round"] = (1, "x=>x<0?-Math.round(-x):Math.round(x)"),
            ["rem"] = (2, "(x,y)=>x%y")
        };

    /// <summary>What a build reports: code, message, source index, span, and whether it is only a warning.</summary>
    public delegate void Reporter(string code, string message, int sourceIndex, TextSpan span, bool warning);

    /// <summary>
    /// The JavaScript bridge to append after the module's functions, or null when the module has no <c>@compute</c>
    /// function, when one is outside the subset (an error was reported) or when no toolchain could compile it (a
    /// warning was reported: the functions stay JavaScript).
    /// </summary>
    public static string? Build(BytecodeModule module, FletHost host, IReadOnlyDictionary<int, TypedFunction> typed,
        Reporter report)
    {
        IReadOnlyList<WasmComputeSite> sites = WasmComputeSites.Find(module,
            (code, message, source, span) => report(code, message, source, span, warning: false));
        sites = sites.Where(site => typed.ContainsKey(site.FunctionId)).ToList();
        if (sites.Count == 0)
            return null;

        Dictionary<int, FletValue> constants = WasmCEmitter.ConstantGlobals(module);
        Dictionary<int, string> definitions = [];
        Dictionary<int, WasmCEmitter> emitters = [];
        bool failed = false;
        foreach (WasmComputeSite site in sites)
        {
            Dictionary<int, string> closure = new(definitions);
            Dictionary<int, WasmCEmitter> closureEmitters = new(emitters);
            (int Id, WasmUnsupportedException Reason)? failure = null;

            bool Require(int id)
            {
                if (closure.ContainsKey(id))
                    return true;
                if (failure is not null || !typed.TryGetValue(id, out TypedFunction? function))
                    return false;
                WasmCEmitter emitter = new WasmCEmitter(module, host, function, Require)
                    .WithCallees(callee => typed[callee]).WithConstants(constants);
                closure[id] = ""; // Optimistic, for recursion: a failure below discards the whole closure.
                closureEmitters[id] = emitter;
                try
                {
                    closure[id] = emitter.Emit(id);
                    return true;
                }
                catch (WasmUnsupportedException exception)
                {
                    failure ??= (id, exception);
                    return false;
                }
            }

            if (Require(site.FunctionId) && failure is null)
            {
                definitions = closure;
                emitters = closureEmitters;
                continue;
            }
            failed = true;
            (int failedId, WasmUnsupportedException reason) = failure!.Value;
            // A reason about the function as a whole (its signature) is reported at its @compute, or at the entry of
            // the callee it is about.
            int pc = reason.Pc >= 0 ? reason.Pc : failedId == site.FunctionId ? -1 : module.Functions[failedId].EntryPoint;
            Instruction at = module.Instructions[Math.Clamp(pc, 0, module.Instructions.Count - 1)];
            TextSpan span = pc < 0 ? site.AnnotationSpan : at.Span;
            int sourceIndex = pc < 0 ? site.SourceIndex : at.SourceIndex;
            string where = failedId == site.FunctionId
                ? ""
                : $" through '{Bare(module.Functions[failedId].Name)}', which it calls,";
            report("FLETJS020",
                $"The @compute function '{site.Name}' is outside the compute subset{where}: {reason.Message}. " +
                "A compute function takes Int, Float, Bool, List<Float> and List<Int>, returns Int, Float or Bool, " +
                "and calls only std.math, len, min, max, clamp, Int, Float and functions of the same subset.",
                sourceIndex, span, warning: false);
        }
        if (failed)
            return null;

        string c = CSource(sites, definitions, emitters);
        WasmToolchain.Result compiled = WasmToolchain.Compile(c);
        WasmComputeSite first = sites[0];
        if (compiled.Wasm is null)
        {
            report(compiled.Missing ? "FLETJS022" : "FLETJS023",
                compiled.Missing
                    ? "The @compute functions stay JavaScript: no clang able to target wasm32 was found " +
                      "(LLVM's clang and wasm-ld on PATH, or FROG_CLANG naming clang)."
                    : "The @compute functions could not be compiled to WebAssembly: " + compiled.Error,
                first.SourceIndex, first.AnnotationSpan, warning: compiled.Missing);
            return null;
        }
        return Bridge(sites, emitters, compiled.Wasm);
    }

    private static string Bare(string name)
    {
        string bare = name.Split('(')[0];
        return bare;
    }

    private static string CSource(IReadOnlyList<WasmComputeSite> sites, Dictionary<int, string> definitions,
        Dictionary<int, WasmCEmitter> emitters)
    {
        StringBuilder c = new();
        c.Append(Prelude);
        foreach ((string name, (int arguments, _)) in MathImports)
        {
            c.Append("__attribute__((import_module(\"m\"),import_name(\"").Append(name).Append("\"))) double fl_m_")
                .Append(name).Append('(').Append(string.Join(',', Enumerable.Repeat("double", arguments))).Append(");\n");
        }
        c.Append(PreludeAfterImports);
        foreach (int id in definitions.Keys.Order())
            c.Append(emitters[id].Signature(id)).Append(";\n");
        foreach (int id in definitions.Keys.Order())
            c.Append(definitions[id]);
        foreach (WasmComputeSite site in sites.DistinctBy(site => site.FunctionId))
        {
            WasmCEmitter emitter = emitters[site.FunctionId];
            int count = emitter.ParameterCount;
            string export = "x" + site.FunctionId.ToString(CultureInfo.InvariantCulture);
            WasmType result = emitter.ReturnType();
            c.Append("__attribute__((export_name(\"").Append(export).Append("\"))) ")
                .Append(result switch { WasmType.I64 or WasmType.F64 => "double", WasmType.Bool => "int", _ => "void" })
                .Append(' ').Append(export).Append('(');
            List<string> parameters = [];
            List<string> arguments = [];
            for (int index = 0; index < count; index++)
            {
                WasmType type = emitter.ParameterType(index);
                string name = "a" + index.ToString(CultureInfo.InvariantCulture);
                if (WasmCEmitter.IsList(type))
                {
                    // A list: where its doubles are, how many, and where its "written" flag is.
                    parameters.Add("int " + name + "p,int " + name + "n,int " + name + "d");
                    arguments.Add("(fl_list){(double*)" + name + "p," + name + "n,(int*)" + name + "d}");
                    continue;
                }
                parameters.Add((type == WasmType.Bool ? "int " : "double ") + name);
                arguments.Add(type == WasmType.I64 ? "(int64_t)" + name : name);
            }
            c.Append(parameters.Count == 0 ? "void" : string.Join(',', parameters)).Append("){");
            string call = WasmCEmitter.Name(site.FunctionId) + "(" + string.Join(',', arguments) + ")";
            c.Append(result switch
            {
                WasmType.Void => call + ";",
                WasmType.I64 => "return fl_out(" + call + ");",
                _ => "return " + call + ";"
            });
            c.Append("}\n");
        }
        return c.ToString();
    }

    /// <summary>
    /// The bridge: the module bytes, an instance made synchronously where the browser allows it (else
    /// asynchronously, the JavaScript functions serving until it is ready), and each <c>@compute</c> function's name
    /// rebound to a guard that calls the export.
    /// </summary>
    private static string Bridge(IReadOnlyList<WasmComputeSite> sites, Dictionary<int, WasmCEmitter> emitters, byte[] wasm)
    {
        StringBuilder js = new();
        js.Append("// @compute: ").Append(string.Join(", ", sites.Select(site => site.Name).Distinct()))
            .Append(" run as WebAssembly (").Append(wasm.Length.ToString(CultureInfo.InvariantCulture))
            .Append(" bytes); the JavaScript functions remain the fallback.\n");
        js.Append("let $W=null;{const $wz=\"").Append(System.Convert.ToBase64String(wasm)).Append("\";\n");
        js.Append("const $wi={m:{").Append(string.Join(',', MathImports.Select(entry => entry.Key + ":" + entry.Value.Js)))
            .Append("}};\n");
        js.Append("let $wh=0;\n");
        // The page's switch: globalThis.frogletCompute.wasm = false sends every compute function to its JavaScript
        // version, the same code, without a second copy in the source (to compare both, or to rule wasm out).
        js.Append("const $wc=globalThis.frogletCompute||(globalThis.frogletCompute={wasm:true});\n");
        // $wg grows the memory to hold o bytes; $wp copies a list in (false: an element the export cannot take, a
        // BigInt or a non-number); $wb copies it back when the function set its flag, bumping its version as $si does.
        js.Append("const $wg=o=>{const m=$W.memory,n=o-m.buffer.byteLength;if(n>0)m.grow(Math.ceil(n/65536))};\n");
        js.Append("const $wp=(a,d,p,int)=>{const b=$W.memory.buffer;new Int32Array(b,d,1)[0]=0;const v=new Float64Array(b,p,a.length);")
            .Append("for(let i=0;i<a.length;i++){const x=a[i];if(typeof x==\"number\")v[i]=x;else if(!int&&x!==null&&typeof x==\"object\"&&typeof x.f==\"number\")v[i]=x.f;else return false}return true};\n");
        js.Append("const $wb=(a,d,p,int)=>{const b=$W.memory.buffer;if(!new Int32Array(b,d,1)[0])return;const v=new Float64Array(b,p,a.length);")
            .Append("for(let i=0;i<a.length;i++){const y=v[i];if(int){if(a[i]!==y)a[i]=y}else if(!Object.is(a[i].f,y))a[i]=new a[i].constructor(y)}a.v=(a.v|0)+1};\n");
        js.Append("const $wo=e=>{$W=e;$wh=(e.__heap_base.value+7)&~7;\n");
        foreach (WasmComputeSite site in sites.DistinctBy(site => site.FunctionId))
        {
            WasmCEmitter emitter = emitters[site.FunctionId];
            int count = emitter.ParameterCount;
            string name = JsFunctionEmitter.FunctionName(site.FunctionId);
            string export = "x" + site.FunctionId.ToString(CultureInfo.InvariantCulture);
            string parameters = string.Join(',', Enumerable.Range(0, count).Select(index => "l" + index.ToString(CultureInfo.InvariantCulture)));
            string fallback = "return j(" + parameters + ")";
            List<string> guards = ["$wc.wasm===false"];
            List<int> lists = [];
            for (int index = 0; index < count; index++)
            {
                WasmType type = emitter.ParameterType(index);
                // An Int beyond 2^53 is a BigInt, which the export's double cannot take exactly.
                if (type == WasmType.I64)
                    guards.Add("typeof l" + index.ToString(CultureInfo.InvariantCulture) + "!=\"number\"");
                if (WasmCEmitter.IsList(type))
                    lists.Add(index);
            }
            // The same list passed twice would be two copies in the instance's memory: the JavaScript function
            // keeps the aliasing exact.
            for (int a = 0; a < lists.Count; a++)
            {
                for (int b = a + 1; b < lists.Count; b++)
                    guards.Add("l" + lists[a].ToString(CultureInfo.InvariantCulture) + "===l" + lists[b].ToString(CultureInfo.InvariantCulture));
            }
            js.Append("{const w=e.").Append(export).Append(",j=").Append(name).Append(';').Append(name)
                .Append("=function(").Append(parameters).Append("){");
            js.Append("if(").Append(string.Join("||", guards)).Append(')').Append(fallback).Append(';');
            List<string> arguments = [];
            if (lists.Count > 0)
            {
                // Each list: an 8-byte "written" flag, then its elements as doubles, from the heap's base. A copy in
                // (O(n), unboxing each Float) and, only when the function wrote the list, a copy back.
                js.Append("let o=$wh;");
                foreach (int index in lists)
                {
                    string i = index.ToString(CultureInfo.InvariantCulture);
                    js.Append("const d").Append(i).Append("=o,p").Append(i).Append("=o+8;o=p").Append(i).Append("+8*l").Append(i).Append(".length;");
                }
                js.Append("$wg(o);");
                foreach (int index in lists)
                {
                    string i = index.ToString(CultureInfo.InvariantCulture);
                    bool integer = emitter.ParameterType(index) == WasmType.ListI64;
                    js.Append("if(!$wp(l").Append(i).Append(",d").Append(i).Append(",p").Append(i).Append(integer ? ",1" : ",0")
                        .Append("))").Append(fallback).Append(';');
                }
            }
            for (int index = 0; index < count; index++)
            {
                string i = index.ToString(CultureInfo.InvariantCulture);
                arguments.Add(lists.Contains(index) ? "p" + i + ",l" + i + ".length,d" + i : "l" + i);
            }
            string call = "w(" + string.Join(',', arguments) + ")";
            if (emitter.ReturnType() == WasmType.Bool)
                call += "!==0";
            // A trap (an overflow, a division by zero, an index out of bounds...) is the JavaScript function's to
            // report, as the virtual machine does: it runs again on the lists, untouched until the call succeeds.
            js.Append("let r;try{r=").Append(call).Append("}catch(_){").Append(fallback).Append('}');
            foreach (int index in lists)
            {
                string i = index.ToString(CultureInfo.InvariantCulture);
                bool integer = emitter.ParameterType(index) == WasmType.ListI64;
                js.Append("$wb(l").Append(i).Append(",d").Append(i).Append(",p").Append(i).Append(integer ? ",1" : ",0").Append(");");
            }
            js.Append("return r}}\n");
        }
        js.Append("};\n");
        js.Append("if(typeof WebAssembly==\"object\"&&typeof atob==\"function\"){const b=Uint8Array.from(atob($wz),c=>c.charCodeAt(0));\n");
        js.Append("try{$wo(new WebAssembly.Instance(new WebAssembly.Module(b),$wi).exports)}");
        js.Append("catch(_){WebAssembly.instantiate(b,$wi).then(r=>$wo(r.instance.exports),()=>{})}}}\n");
        return js.ToString();
    }

    private const string Prelude = """
        // Generated by frog build --target web for the @compute functions. Do not edit.
        // An Int multiplication's overflow check is a 128-bit product, which LLVM calls compiler-rt's __multi3 for on
        // wasm32; with no compiler-rt linked, here it is, from 32-bit halves.
        typedef unsigned long long fl_u64;
        __int128 __multi3(__int128 a,__int128 b){fl_u64 al=(fl_u64)a,ah=(fl_u64)(a>>64),bl=(fl_u64)b,bh=(fl_u64)(b>>64);
        fl_u64 a0=al&0xffffffffULL,a1=al>>32,b0=bl&0xffffffffULL,b1=bl>>32;
        fl_u64 p00=a0*b0,p01=a0*b1,p10=a1*b0,p11=a1*b1;
        fl_u64 mid=(p00>>32)+(p01&0xffffffffULL)+(p10&0xffffffffULL);
        fl_u64 lo=(p00&0xffffffffULL)|(mid<<32);
        fl_u64 hi=p11+(p01>>32)+(p10>>32)+(mid>>32)+al*bh+ah*bl;
        return (__int128)(((unsigned __int128)hi<<64)|lo);}
        typedef long long int64_t;
        #define FL_SAFE 9007199254740991LL
        #define FL_MIN (-9223372036854775807LL-1)

        """;

    private const string PreludeAfterImports = """
        typedef struct{double* p;int n;int* d;} fl_list;
        static inline int fl_ix(int n,int64_t i){if(i<0)i+=n;if(i<0||i>=n)__builtin_trap();return (int)i;}
        static inline double fl_getf(fl_list l,int64_t i){return l.p[fl_ix(l.n,i)];}
        static inline int64_t fl_geti(fl_list l,int64_t i){return (int64_t)l.p[fl_ix(l.n,i)];}
        static inline double fl_setf(fl_list l,int64_t i,double v){l.p[fl_ix(l.n,i)]=v;*l.d=1;return v;}
        static inline int64_t fl_seti(fl_list l,int64_t i,int64_t v){if(v>FL_SAFE||v< -FL_SAFE)__builtin_trap();l.p[fl_ix(l.n,i)]=(double)v;*l.d=1;return v;}
        typedef struct{double* p;int* d;} fl_ref;
        static inline fl_ref fl_xr(fl_list l,int64_t i){fl_ref r={l.p+fl_ix(l.n,i),l.d};return r;}
        static inline double fl_wf(fl_ref r,double v){*r.p=v;*r.d=1;return v;}
        static inline int64_t fl_wi(fl_ref r,int64_t v){if(v>FL_SAFE||v< -FL_SAFE)__builtin_trap();*r.p=(double)v;*r.d=1;return v;}
        static inline int64_t fl_iadd(int64_t a,int64_t b){int64_t r;if(__builtin_add_overflow(a,b,&r))__builtin_trap();return r;}
        static inline int64_t fl_isub(int64_t a,int64_t b){int64_t r;if(__builtin_sub_overflow(a,b,&r))__builtin_trap();return r;}
        static inline int64_t fl_imul(int64_t a,int64_t b){int64_t r;if(__builtin_mul_overflow(a,b,&r))__builtin_trap();return r;}
        static inline int64_t fl_idiv(int64_t a,int64_t b){if(b==0||(a==FL_MIN&&b==-1))__builtin_trap();return a/b;}
        static inline int64_t fl_irem(int64_t a,int64_t b){if(b==0||(a==FL_MIN&&b==-1))__builtin_trap();return a%b;}
        static inline int64_t fl_ineg(int64_t a){if(a==FL_MIN)__builtin_trap();return -a;}
        static inline int64_t fl_imin(int64_t a,int64_t b){return a<b?a:b;}
        static inline int64_t fl_imax(int64_t a,int64_t b){return a>b?a:b;}
        static inline int64_t fl_iclamp(int64_t v,int64_t a,int64_t b){if(a>b)__builtin_trap();return v<a?a:v>b?b:v;}
        static inline double fl_fdiv(double a,double b){if(b==0)__builtin_trap();return a/b;}
        static inline double fl_frem(double a,double b){if(b==0)__builtin_trap();return fl_m_rem(a,b);}
        static inline double fl_fclamp(double v,double a,double b){if(a!=a||b!=b||a>b)__builtin_trap();return __builtin_wasm_min_f64(__builtin_wasm_max_f64(v,a),b);}
        static inline int fl_feq(double a,double b){return a==b||(a!=a&&b!=b);}
        static inline int64_t fl_step(int64_t s){if(s==0)__builtin_trap();return s;}
        static inline int64_t fl_ftoi(double x){if(!(x>=-9223372036854775808.0&&x<9223372036854775808.0))__builtin_trap();return (int64_t)x;}
        static inline double fl_out(int64_t r){if(r>FL_SAFE||r< -FL_SAFE)__builtin_trap();return (double)r;}

        """;
}
