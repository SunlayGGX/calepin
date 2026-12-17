using System.Runtime.InteropServices;
using static Calepin.Sci;

namespace Calepin;

/// <summary>A language Calepin can color and fold, with one of Lexilla's lexers.</summary>
/// <param name="Files">Extensions (".c") and whole file names ("Makefile"), separated by spaces.</param>
/// <param name="Keywords">Keyword lists, in the lexer's order.</param>
/// <param name="Props">Lexer properties as "name=value;name=value".</param>
public sealed record Language(string Name, string Lexer, string Files, string[] Keywords, string Props = "");

public static unsafe partial class Languages
{
    // ---- Keyword lists ---------------------------------------------------------------------------------------

    const string CKeys = "break case const continue default do else enum extern for goto if inline register restrict return sizeof static struct switch typedef union volatile while alignas alignof constexpr false nullptr static_assert thread_local true typeof _Alignas _Alignof _Atomic _Generic _Noreturn _Static_assert _Thread_local";
    const string CTypes = "auto bool char double float int long short signed unsigned void wchar_t char8_t char16_t char32_t size_t ssize_t ptrdiff_t intptr_t uintptr_t int8_t int16_t int32_t int64_t uint8_t uint16_t uint32_t uint64_t _Bool _Complex FILE";
    const string CppKeys = CKeys + " and and_eq asm bitand bitor catch class co_await co_return co_yield compl concept const_cast consteval constinit decltype delete dynamic_cast explicit export final friend import module mutable namespace new noexcept not not_eq operator or or_eq override private protected public reinterpret_cast requires static_cast template this throw try typeid typename using virtual xor xor_eq";
    const string JavaKeys = "abstract assert break case catch class const continue default do else enum extends final finally for goto if implements import instanceof interface native new non-sealed package permits private protected public record return sealed static strictfp super switch synchronized this throw throws transient try var volatile while yield true false null";
    const string JsKeys = "async await break case catch class const continue debugger default delete do else export extends false finally for from function get if import in instanceof let new null of return set static super switch this throw true try typeof undefined var void while with yield";
    const string JsGlobals = "Array ArrayBuffer BigInt Boolean Date Error JSON Map Math Number Object Promise Proxy Reflect RegExp Set String Symbol WeakMap WeakSet console document globalThis window require module exports process";
    const string PhpKeys = "abstract and array as break callable case catch class clone const continue declare default do echo else elseif empty enddeclare endfor endforeach endif endswitch endwhile enum extends false final finally fn for foreach function global goto if implements include include_once instanceof insteadof interface isset list match namespace new null or print private protected public readonly require require_once return self static switch throw trait true try unset use var while xor yield parent";
    const string VbKeys = "addhandler addressof alias and andalso as async await boolean byref byte byval call case catch cbool cbyte cchar cdate cdbl cdec char cint class clng cobj const continue csbyte cshort csng cstr ctype cuint culng cushort date decimal declare default delegate dim directcast do double each else elseif end endif enum erase error event exit false finally for friend function get gettype global gosub goto handles if implements imports in inherits integer interface is isnot iterator let lib like long loop me mod module mustinherit mustoverride mybase myclass namespace narrowing new next not nothing notinheritable notoverridable object of on operator option optional or orelse overloads overridable overrides paramarray partial private property protected public raiseevent readonly redim rem removehandler resume return sbyte select set shadows shared short single static step stop string structure sub synclock then throw to true try trycast typeof uinteger ulong ushort using variant wend when while widening with withevents writeonly xor yield";
    const string CFold = "fold.preprocessor=1;lexer.cpp.track.preprocessor=0";
    const string Underscores = "lexer.cpp.track.preprocessor=0;lexer.cpp.digit.separator=_";

    /// <summary>The Language menu, in this order.</summary>
    public static readonly Language[] All =
    [
        new("Ada", "ada", ".ada .adb .ads", ["abort abs abstract accept access aliased all and array at begin body case constant declare delay delta digits do else elsif end entry exception exit for function generic goto if in interface is limited loop mod new not null of or others out overriding package pragma private procedure protected raise range record rem renames requeue return reverse select separate some subtype synchronized tagged task terminate then type until use when while with xor"]),
        new("Assembly", "asm", ".asm .s .inc .nasm", ["aaa aad aam aas adc add and call cbw cdq clc cld cli cmc cmp cmps cmpxchg cpuid cwd cwde daa das dec div enter hlt idiv imul in inc int into iret ja jae jb jbe jc jcxz je jecxz jg jge jl jle jmp jna jnae jnb jnbe jnc jne jng jnge jnl jnle jno jnp jns jnz jo jp jpe jpo js jz lahf lds lea leave les lods loop loope loopne mov movs movsx movzx mul neg nop not or out pop popa popad popf push pusha pushad pushf rcl rcr rep repe repne ret rol ror sahf sal sar sbb scas seta setb sete setne shl shr stc std sti stos sub syscall test xchg xor",
            "", "al ah ax eax rax bl bh bx ebx rbx cl ch cx ecx rcx dl dh dx edx rdx si esi rsi di edi rdi bp ebp rbp sp esp rsp r8 r9 r10 r11 r12 r13 r14 r15 cs ds es fs gs ss eip rip",
            "section segment ends proc endp db dw dd dq dt resb resw resd resq equ times global extern bits org align macro endm include"]),
        new("Batch", "batch", ".bat .cmd .nt", ["assoc break call cd chdir cls color copy date defined del dir do echo else endlocal equ erase errorlevel exist exit for ftype geq goto gtr if in leq lss md mkdir mklink move neq not nul path pause popd prompt pushd rd rem ren rename rmdir set setlocal shift start time title type ver verify vol",
            "attrib choice cmd find findstr ipconfig msiexec net ping powershell reg robocopy sc schtasks taskkill tasklist timeout where whoami xcopy"]),
        new("C", "cpp", ".c", [CKeys, CTypes], CFold),
        new("C#", "cpp", ".cs .csx", ["abstract as base break case catch checked class const continue default delegate do else enum event explicit extern false finally fixed for foreach goto if implicit in interface internal is lock namespace new null operator out override params private protected public readonly ref return sealed sizeof stackalloc static struct switch this throw true try typeof unchecked unsafe using virtual volatile while add alias and async await by descending dynamic equals file from get global group init into join let managed nameof not notnull on or orderby partial record remove required scoped select set unmanaged value var when where with yield",
            "bool byte char decimal double float int long nint nuint object sbyte short string uint ulong ushort void"], Underscores + ";lexer.cpp.triplequoted.strings=1"),
        new("C++", "cpp", ".h .cpp .cxx .cc .c++ .hpp .hxx .hh .h++ .inl .ipp .ixx .cppm .tpp", [CppKeys, CTypes], CFold),
        new("CMake", "cmake", ".cmake CMakeLists.txt", ["add_compile_definitions add_compile_options add_custom_command add_custom_target add_definitions add_dependencies add_executable add_library add_link_options add_subdirectory add_test cmake_minimum_required cmake_parse_arguments cmake_path cmake_policy configure_file else elseif enable_language enable_testing endforeach endfunction endif endmacro endwhile execute_process file find_file find_library find_package find_path find_program foreach function get_filename_component get_property get_target_property if include include_directories install link_directories link_libraries list macro message option project return set set_property set_target_properties string target_compile_definitions target_compile_features target_compile_options target_include_directories target_link_libraries target_link_options target_sources unset while"]),
        new("CoffeeScript", "coffeescript", ".coffee .litcoffee", ["and await break by catch class continue debugger default delete do else export extends false finally for from if import in instanceof is isnt loop new no not null of off on or return super switch then this throw true try typeof undefined unless until when while yes yield"]),
        new("CSS", "css", ".css .scss .less", []),
        new("D", "d", ".d .di", ["abstract alias align asm assert auto body bool break byte case cast catch cdouble cent cfloat char class const continue creal dchar debug default delegate delete deprecated do double else enum export extern false final finally float for foreach foreach_reverse function goto idouble if ifloat immutable import in inout int interface invariant ireal is lazy long macro mixin module new nothrow null out override package pragma private protected public pure real ref return scope shared short static struct super switch synchronized template this throw true try typeid typeof ubyte ucent uint ulong union unittest ushort version void wchar while with"]),
        new("Dart", "dart", ".dart", ["abstract as assert async await base break case catch class const continue covariant default deferred do dynamic else enum export extends extension external factory false final finally for Function get hide if implements import in interface is late library mixin new null of on operator part required rethrow return sealed set show static super switch sync this throw true try type typedef var void when while with yield",
            "", "", "bool double int num Object String List Map Set Future Stream Iterable Never Null"]),
        new("Diff", "diff", ".diff .patch .rej", []),
        new("Erlang", "erlang", ".erl .hrl", ["after and andalso band begin bnot bor bsl bsr bxor case catch cond div else end fun if let maybe not of or orelse receive rem try when xor"]),
        new("F#", "fsharp", ".fs .fsi .fsx", ["abstract and as assert base begin class default delegate do done downcast downto elif else end exception extern false finally fixed for fun function global if in inherit inline interface internal lazy let match member module mutable namespace new not null of open or override private public rec return select sig static struct then to true try type upcast use val void when while with yield"]),
        new("Fortran", "fortran", ".f90 .f95 .f03 .f08 .f .for .f77", ["allocatable allocate assign associate backspace block call case character class close common complex contains continue cycle data deallocate default dimension do double else elseif elsewhere end enddo endif entry enum equivalence exit external file forall format function go goto if implicit import include inquire integer intent interface intrinsic kind len logical module namelist none nullify only open operator optional out parameter pause pointer precision print private procedure program protected public pure read real recursive result return rewind save select sequence stop subroutine target then to type use value volatile wait where while write"]),
        new("Go", "cpp", ".go", ["break case chan const continue default defer else fallthrough for func go goto if import interface map package range return select struct switch type var true false nil iota",
            "any bool byte comparable complex64 complex128 error float32 float64 int int8 int16 int32 int64 rune string uint uint8 uint16 uint32 uint64 uintptr append cap clear close complex copy delete imag len make max min new panic print println real recover"], Underscores + ";lexer.cpp.backquoted.strings=1"),
        new("Groovy", "cpp", ".groovy .gradle .gvy", [JavaKeys + " as def in trait", "boolean byte char double float int long short void String Object"], Underscores + ";lexer.cpp.triplequoted.strings=1"),
        new("Haskell", "haskell", ".hs .lhs", ["anyclass as case class data default deriving do else family forall foreign hiding if import in infix infixl infixr instance let mdo module newtype of pattern qualified role static stock then type via where"]),
        new("HTML", "hypertext", ".html .htm .xhtml .shtml .hta .vue .svelte", ["", JsKeys, "", "", PhpKeys], "lexer.html.allow.php=1"),
        new("INI", "props", ".ini .cfg .conf .inf .properties .editorconfig .gitconfig .desktop .url .prop", []),
        new("Inno Setup", "inno", ".iss .isl", ["code components custommessages dirs files icons ini installdelete langoptions languages messages registry run setup tasks types uninstalldelete uninstallrun",
            "allowcancelduringinstall allownoicons alwaysrestart appid appname apppublisher apppublisherurl appsupporturl appupdatesurl appversion architecturesallowed architecturesinstallin64bitmode compression createappdir defaultdirname defaultgroupname disabledirpage disableprogramgrouppage licensefile outputbasefilename outputdir privilegesrequired privilegesrequiredoverridesallowed setupiconfile solidcompression uninstalldisplayicon versioninfoversion wizardstyle",
            "name source destdir destname flags tasks components check description filename parameters workingdir iconfilename root subkey valuetype valuename valuedata type languages statusmsg runonceid",
            "define include if ifdef ifndef else elif endif emit expr insert pragma sub endsub for error",
            "and array begin break case const continue div do downto else end except exit false finally for function if in mod nil not of or procedure program record repeat result set shl shr string then to true try type until var while with xor"]),
        new("Java", "cpp", ".java .jav .jsh", [JavaKeys, "boolean byte char double float int long short void String Object"], Underscores + ";lexer.cpp.triplequoted.strings=1"),
        new("JavaScript", "cpp", ".js .mjs .cjs .jsx", [JsKeys, JsGlobals], Underscores + ";lexer.cpp.backquoted.strings=1;lexer.cpp.allow.dollars=1"),
        new("JSON", "json", ".json .jsonc .json5 .geojson .webmanifest .har .ipynb .babelrc .eslintrc .jshintrc", ["true false null"], "lexer.json.allow.comments=1;lexer.json.escape.sequence=1"),
        new("Julia", "julia", ".jl", ["baremodule begin break catch const continue do else elseif end export false finally for function global if import let local macro module quote return struct true try using while abstract mutable primitive type where in isa nothing missing"]),
        new("Kotlin", "cpp", ".kt .kts", ["abstract actual annotation as break by catch class companion const constructor continue crossinline data delegate do dynamic else enum expect external false field file final finally for fun get if import in infix init inline inner interface internal is lateinit noinline null object open operator out override package param private property protected public receiver reified return sealed set setparam super suspend tailrec this throw true try typealias typeof val value var vararg when where while",
            "Any Array Boolean Byte Char Double Float Int List Long Map Nothing Set Short String Unit"], Underscores + ";lexer.cpp.triplequoted.strings=1"),
        new("LaTeX", "latex", ".tex .sty .ltx .dtx", []),
        new("Lisp", "lisp", ".lisp .lsp .cl .el .scm .ss .rkt .clj .cljs", ["and apply block car case cdr cond cons define defclass defconstant defgeneric defmacro defmethod defparameter defstruct defun defvar do dolist dotimes funcall function handler-case if lambda let let* list loop mapcar nil not or progn quote return return-from setf setq t typecase unless unwind-protect when"]),
        new("Lua", "lua", ".lua .luau .rockspec", ["and break do else elseif end false for function goto if in local nil not or repeat return then true until while",
            "assert collectgarbage dofile error getmetatable ipairs load loadfile next pairs pcall print rawequal rawget rawlen rawset require select setmetatable tonumber tostring type xpcall _G _VERSION"]),
        new("Makefile", "makefile", ".mk .mak .make Makefile GNUmakefile", []),
        new("Markdown", "markdown", ".md .markdown .mdown .mkd .mkdn", [], "lexer.markdown.header.eolfill=1"),
        new("MATLAB", "matlab", ".m .mlx", ["break case catch classdef continue else elseif end false for function global if otherwise parfor persistent return spmd switch true try while"]),
        new("Nim", "nim", ".nim .nims .nimble", ["addr and as asm bind block break case cast concept const continue converter defer discard distinct div do elif else end enum except export false finally for from func if import in include interface is isnot iterator let macro method mixin mod nil not notin object of or out proc ptr raise ref return shl shr static template true try tuple type using var when while xor yield"]),
        new("NSIS", "nsis", ".nsi .nsh", []),
        new("Objective-C", "cpp", ".mm", [CKeys + " autoreleasepool catch class end finally implementation interface nil Nil NO private property protocol public selector self super synthesize throw try YES", CTypes + " id instancetype BOOL SEL IMP NSString NSArray NSDictionary NSObject NSInteger NSUInteger CGFloat"], CFold),
        new("OCaml", "caml", ".ml .mli", ["and as assert asr begin class constraint do done downto else end exception external false for fun function functor if in include inherit initializer land lazy let lor lsl lsr lxor match method mod module mutable new nonrec object of open or private rec sig struct then to true try type val virtual when while with"]),
        new("Pascal", "pascal", ".pas .pp .dpr .dpk .lpr", ["absolute abstract and array as asm assembler begin case cdecl class const constructor default destructor div do downto dynamic else end except exports external false file finalization finally for forward function goto if implementation in inherited initialization inline interface is label library mod nil not object of on or out overload override packed private procedure program property protected public published raise read record reintroduce repeat resourcestring result safecall self set shl shr stdcall string then threadvar to true try type unit until uses var virtual while with write xor"]),
        new("Perl", "perl", ".pl .pm .pod .t .psgi", ["__DATA__ __END__ __FILE__ __LINE__ __PACKAGE__ and chomp chop close cmp continue defined delete die do each else elsif eq exists for foreach ge grep gt if join keys last le length local lt map my ne next no open or our package pop print printf push qw redo ref require return scalar shift sort splice split sprintf sub substr undef unless unshift until use values wantarray warn while xor"]),
        new("PHP", "hypertext", ".php .php3 .php4 .php5 .phtml .phps", ["", JsKeys, "", "", PhpKeys], "lexer.html.allow.php=1"),
        new("PowerShell", "powershell", ".ps1 .psm1 .psd1 .ps1xml", ["begin break catch class clean continue data define do dynamicparam else elseif end enum exit filter finally for foreach from function hidden if in inlinescript param parallel process return sequence static switch throw trap try until using var while workflow",
            "add-content add-type compare-object compress-archive convertfrom-json convertto-json copy-item expand-archive export-csv export-modulemember foreach-object format-list format-table get-childitem get-command get-content get-date get-filehash get-help get-item get-itemproperty get-location get-member get-process get-service get-variable group-object import-csv import-module invoke-command invoke-expression invoke-restmethod invoke-webrequest join-path measure-object move-item new-item new-object out-file out-null out-string pop-location push-location read-host remove-item rename-item resolve-path select-object select-string set-content set-item set-itemproperty set-location set-variable sort-object split-path start-process start-service start-sleep stop-process stop-service tee-object test-path where-object write-debug write-error write-host write-output write-progress write-verbose write-warning",
            "cat cd cls copy cp del dir echo gc gci gi iex irm iwr ls mv ni pwd ri rm sc select sleep sort where"]),
        new("Python", "python", ".py .pyw .pyi .pyx .pxd .gyp .gypi .bzl SConstruct SConscript", ["False None True and as assert async await break case class continue def del elif else except finally for from global if import in is lambda match nonlocal not or pass raise return try type while with yield",
            "abs aiter all anext any ascii bin bool breakpoint bytearray bytes callable chr classmethod cls compile complex delattr dict dir divmod enumerate eval exec filter float format frozenset getattr globals hasattr hash help hex id input int isinstance issubclass iter len list locals map max memoryview min next object oct open ord pow print property range repr reversed round self set setattr slice sorted staticmethod str sum super tuple type vars zip"], "fold.quotes.python=1"),
        new("R", "r", ".r .rprofile", ["break else FALSE for function if in Inf NA NA_character_ NA_complex_ NA_integer_ NA_real_ NaN next NULL repeat return TRUE while library require"]),
        new("Registry", "registry", ".reg", []),
        new("Ruby", "ruby", ".rb .rbw .rake .gemspec .ru Rakefile Gemfile Vagrantfile", ["BEGIN END __ENCODING__ __END__ __FILE__ __LINE__ alias and attr_accessor attr_reader attr_writer begin break case class def defined? do else elsif end ensure extend false for if in include lambda loop module next nil not or private proc protected public puts raise redo require require_relative rescue retry return self super then true undef unless until when while yield"]),
        new("Rust", "rust", ".rs", ["as async await break const continue crate dyn else enum extern false fn for if impl in let loop match mod move mut pub ref return self Self static struct super trait true type union unsafe use where while abstract become box do final macro override priv try typeof unsized virtual yield",
            "bool char f32 f64 i8 i16 i32 i64 i128 isize str u8 u16 u32 u64 u128 usize Box Err None Ok Option Result Some String Vec"]),
        new("Scala", "cpp", ".scala .sc .sbt", ["abstract case catch class def derives do else end enum export extends false final finally for forSome given if implicit import lazy match new null object override package private protected return sealed super then this throw trait true try type using val var while with yield",
            "Any AnyRef AnyVal Boolean Byte Char Double Float Int List Long Map Nothing Null Option Seq Short String Unit"], Underscores + ";lexer.cpp.triplequoted.strings=1"),
        new("Shell", "bash", ".sh .bash .zsh .ksh .bashrc .bash_profile .zshrc .profile .ebuild PKGBUILD", ["alias break case cd continue coproc declare do done echo elif else esac eval exec exit export false fi for function getopts if in let local printf pwd read readonly return select set shift source test then time trap true typeset unset until wait while"]),
        new("SQL", "sql", ".sql .ddl .dml .psql .pgsql", ["add all alter and any as asc authorization backup begin between break browse bulk by cascade case check checkpoint close clustered coalesce collate column commit compute constraint contains continue convert create cross current current_date current_time current_timestamp current_user cursor database dbcc deallocate declare default delete deny desc disk distinct distributed drop dump else end errlvl escape except exec execute exists exit external fetch file fillfactor for foreign freetext from full function goto grant group having holdlock identity if in index inner insert intersect into is join key kill left like limit lineno load merge national nocheck nonclustered not null nullif of off offset offsets on only open option or order outer over partition percent pivot plan precision primary print proc procedure public raiserror read readtext reconfigure recursive references replication restore restrict return returning revert revoke right rollback row rowcount rows rule save schema select session_user set setuser shutdown some statistics system_user table tablesample textsize then to top tran transaction trigger truncate union unique unpivot update updatetext use user values varying view waitfor when where while window with",
            "avg bigint binary bit blob boolean char count date datetime datetime2 decimal double float int integer json max min money nchar ntext numeric nvarchar real serial smallint sum text time timestamp tinyint uniqueidentifier uuid varbinary varchar xml"]),
        new("Swift", "cpp", ".swift", ["actor any as associatedtype async await break case catch class continue convenience default defer deinit do dynamic else enum extension fallthrough false fileprivate final for func guard if import in indirect init inout internal is lazy let mutating nil nonmutating open operator optional override precedencegroup private protocol public repeat required rethrows return self Self some static struct subscript super switch throw throws true try typealias unowned var weak where while",
            "Any Array Bool Character Dictionary Double Float Int Int8 Int16 Int32 Int64 Optional Set String UInt UInt8 UInt16 UInt32 UInt64 Void"], Underscores + ";lexer.cpp.triplequoted.strings=1"),
        new("Tcl", "tcl", ".tcl .tk .itcl", ["after append apply array break catch cd close concat continue dict else elseif encoding eof error eval exec exit expr fconfigure file flush for foreach format gets glob global if incr info interp join lappend lassign lindex linsert list llength lmap load lrange lrepeat lreplace lreverse lsearch lset lsort namespace open package proc puts pwd read regexp regsub rename return scan seek set socket source split string subst switch tell then time trace unset update uplevel upvar variable vwait while"]),
        new("TOML", "toml", ".toml Cargo.lock Pipfile", ["true false inf nan"]),
        new("TypeScript", "cpp", ".ts .tsx .mts .cts", [JsKeys + " abstract accessor as asserts declare enum implements infer interface is keyof module namespace override private protected public readonly satisfies type unique",
            JsGlobals + " any bigint boolean never number object string symbol unknown"], Underscores + ";lexer.cpp.backquoted.strings=1;lexer.cpp.allow.dollars=1"),
        new("VB.NET", "vb", ".vb", [VbKeys]),
        new("VBScript", "vbscript", ".vbs .vba .bas .frm .cls .wsf", [VbKeys]),
        new("Verilog", "verilog", ".v .sv .svh .vh", ["always always_comb always_ff always_latch and assign automatic begin bit buf byte case casex casez class cmos config default defparam disable edge else end endcase endclass endconfig endfunction endgenerate endinterface endmodule endpackage endprimitive endspecify endtable endtask enum event for force forever fork function generate genvar if import initial inout input int integer interface join localparam logic module nand negedge nmos nor not or output package parameter posedge primitive pulldown pullup real realtime reg release repeat signed specify specparam struct supply0 supply1 table task time tran tri tri0 tri1 typedef unsigned wait wand while wire wor xnor xor"]),
        new("VHDL", "vhdl", ".vhd .vhdl", ["abs access after alias all and architecture array assert attribute begin block body buffer bus case component configuration constant disconnect downto else elsif end entity exit file for function generate generic group guarded if impure in inertial inout is label library linkage literal loop map mod nand new next nor not null of on open or others out package port postponed procedure process pure range record register reject rem report return rol ror select severity signal shared sla sll sra srl subtype then to transport type unaffected units until use variable wait when while with xnor xor",
            "", "", "", "", "bit bit_vector boolean character integer natural positive real signed std_logic std_logic_vector std_ulogic std_ulogic_vector string time unsigned"]),
        new("XML", "xml", ".xml .xaml .xsd .xsl .xslt .svg .rss .atom .plist .config .manifest .resx .csproj .vbproj .vcxproj .fsproj .props .targets .nuspec .wxs .wxi .xul .kml .gpx .dtd .xlf .storyboard", [], "fold.xml.at.tag.open=0"),
        new("YAML", "yaml", ".yml .yaml .clang-format .clang-tidy", ["true false yes no on off null"]),
        new("Zig", "zig", ".zig .zon", ["addrspace align allowzero and anyframe anytype asm async await break callconv catch comptime const continue defer else enum errdefer error export extern false fn for if inline linksection noalias noinline nosuspend null opaque or orelse packed pub resume return struct suspend switch test threadlocal true try undefined union unreachable usingnamespace var volatile while",
            "anyerror anyopaque bool c_int c_long c_uint c_ulong comptime_float comptime_int f16 f32 f64 f80 f128 i8 i16 i32 i64 i128 isize noreturn type u8 u16 u32 u64 u128 usize void"]),
    ];

    public static Language? Find(string? name) => All.FirstOrDefault(l => l.Name == name);

    // ---- Detection -------------------------------------------------------------------------------------------

    static readonly Dictionary<string, Language> ByFile = BuildFileMap();

    static Dictionary<string, Language> BuildFileMap()
    {
        var map = new Dictionary<string, Language>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in All) foreach (var f in l.Files.Split(' ', StringSplitOptions.RemoveEmptyEntries)) map.TryAdd(f, l);
        return map;
    }

    /// <summary>From the file name, else from the first line: "#!/usr/bin/env python", "&lt;?xml".</summary>
    public static Language? Detect(string name, ReadOnlySpan<byte> start)
    {
        var file = Path.GetFileName(name);
        if (ByFile.TryGetValue(file, out var l) || ByFile.TryGetValue(Path.GetExtension(file), out l)) return l;
        // "settings.json.bak", "app.config.template": the extension before the last one.
        if (Path.GetExtension(Path.GetFileNameWithoutExtension(file)) is { Length: > 1 } inner && ByFile.TryGetValue(inner, out l)) return l;
        var head = Encoding.UTF8.GetString(start[..Math.Min(start.Length, 200)]).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        var first = head.Split('\n')[0].Trim();
        if (first.StartsWith("#!"))
        {
            foreach (var (word, lang) in new[] { ("python", "Python"), ("node", "JavaScript"), ("perl", "Perl"), ("ruby", "Ruby"), ("pwsh", "PowerShell"), ("lua", "Lua"), ("php", "PHP"), ("sh", "Shell") })
                if (first.Contains(word)) return Find(lang);
            return null;
        }
        if (head.StartsWith("<?xml")) return Find("XML");
        if (head.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) || head.StartsWith("<html", StringComparison.OrdinalIgnoreCase)) return Find("HTML");
        return null;
    }

    // ---- Lexer and colors ------------------------------------------------------------------------------------

    static readonly delegate* unmanaged<byte*, nint> CreateLexer = LoadLexilla();

    static delegate* unmanaged<byte*, nint> LoadLexilla()
    {
        return NativeLibrary.TryLoad(Path.Combine(AppContext.BaseDirectory, "Lexilla.dll"), out var lib) && NativeLibrary.TryGetExport(lib, "CreateLexer", out var f)
            ? (delegate* unmanaged<byte*, nint>)f : null;
    }

    /// <summary>Gives the text its lexer. The lexer belongs to the text: every view of it gets the same.</summary>
    public static void Attach(Editor e, Language? l)
    {
        nint lexer = 0;
        if (l != null && CreateLexer != null) fixed (byte* name = Encoding.ASCII.GetBytes(l.Lexer + "\0")) lexer = CreateLexer(name);
        e.Send(SCI_SETILEXER, 0, lexer);
        if (lexer == 0) { e.Send(SCI_CLEARDOCUMENTSTYLE); return; }
        for (int i = 0; i < l!.Keywords.Length; i++) e.Send(SCI_SETKEYWORDS, i, l.Keywords[i]);
        foreach (var p in ("fold=1;fold.compact=0;fold.comment=1;fold.html=1;" + l.Props).Split(';', StringSplitOptions.RemoveEmptyEntries))
            e.SetProperty(p[..p.IndexOf('=')], p[(p.IndexOf('=') + 1)..]);
    }

    /// <summary>
    /// Style classes. d: plain, c: comment, s: string, n: number, k: keyword, t: type or second keyword list, p: preprocessor,
    /// o: operator, g: markup tag, a: attribute or key, e: error, h: heading, l: link, v: variable, i: added, r: removed, b: bold, m: italic.
    /// </summary>
    public const string ClassLetters = "csnktpogaehlvir";

    /// <summary>The colors of one view, for the language of its text.</summary>
    public static void Style(Editor e, Language? l)
    {
        if (l == null || !Classes.TryGetValue(l.Lexer, out var map)) return;
        var t = Theme.Current;
        for (int style = 0; style < map.Length; style++)
        {
            char c = map[style];
            if (c == 'd' || style is >= STYLE_DEFAULT and <= STYLE_LASTPREDEFINED) continue;
            int i = ClassLetters.IndexOf(c);
            e.Send(SCI_STYLESETFORE, style, Theme.Sci(i >= 0 ? t.Syntax[i] : t.Text));
            if (c is 'k' or 'h' or 'b') e.Send(SCI_STYLESETBOLD, style, 1);
            if (c is 'c' or 'm') e.Send(SCI_STYLESETITALIC, style, 1);
            if (c == 'l') e.Send(SCI_STYLESETUNDERLINE, style, 1);
        }
    }

    public static bool HasStyles(string lexer) => Classes.ContainsKey(lexer);
}
