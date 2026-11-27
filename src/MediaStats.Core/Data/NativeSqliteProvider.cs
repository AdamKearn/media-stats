using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace MediaStats.Core.Data
{
    /// <summary>
    /// Dependency-free SQLite provider that binds directly to a native SQLite library already
    /// present on the system or shipped with the media server (e_sqlite3, sqlite3, winsqlite3 ...).
    /// Used on Emby, whose SDK does not expose a managed SQLite API, so MediaStats does not need to
    /// ship (and risk conflicting with) its own managed SQLite assemblies.
    /// </summary>
    public sealed class NativeSqliteProvider : ISqliteProvider
    {
        private readonly NativeApi _api;

        public NativeSqliteProvider(IEnumerable<string> extraSearchDirectories = null)
        {
            _api = NativeApi.Load(extraSearchDirectories);
        }

        public string Name => "native:" + _api.LibraryName + " " + _api.Version;

        public ISqlConnection Open(string databasePath) => new NativeConnection(_api, databasePath);

        private sealed class NativeConnection : ISqlConnection
        {
            private const int SQLITE_OK = 0, SQLITE_ROW = 100, SQLITE_DONE = 101;
            private const int SQLITE_INTEGER = 1, SQLITE_FLOAT = 2, SQLITE_NULL = 5;
            private const int OPEN_READWRITE = 0x2, OPEN_CREATE = 0x4, OPEN_FULLMUTEX = 0x10000;
            private static readonly IntPtr Transient = new IntPtr(-1);

            private readonly NativeApi _api;
            private IntPtr _db;

            public NativeConnection(NativeApi api, string path)
            {
                _api = api;
                var rc = _api.open_v2(Utf8Z(path), out _db, OPEN_READWRITE | OPEN_CREATE | OPEN_FULLMUTEX, IntPtr.Zero);
                if (rc != SQLITE_OK)
                {
                    var msg = _db != IntPtr.Zero ? ErrMsg() : "rc=" + rc;
                    if (_db != IntPtr.Zero) _api.close_v2(_db);
                    _db = IntPtr.Zero;
                    throw new InvalidOperationException("Unable to open SQLite database '" + path + "': " + msg);
                }

                _api.busy_timeout(_db, 10000);
            }

            public int Execute(string sql, SqlArgs args = null)
            {
                int changes = 0;
                Run(sql, args, null, () => changes = _api.changes(_db));
                return changes;
            }

            public object Scalar(string sql, SqlArgs args = null)
            {
                object result = null;
                bool first = true;
                Run(sql, args, row =>
                {
                    if (!first) return;
                    first = false;
                    if (row.FieldCount == 0 || row.IsNull(0)) return;
                    var t = ((Row)row).Type(0);
                    result = t == SQLITE_INTEGER ? (object)row.GetInt64(0) : t == SQLITE_FLOAT ? row.GetDouble(0) : row.GetString(0);
                }, null);
                return result;
            }

            public void Query(string sql, SqlArgs args, Action<ISqlRow> onRow) => Run(sql, args, onRow, null);

            /// <summary>Executes every statement in <paramref name="sql"/> (multi-statement scripts are supported).</summary>
            private void Run(string sql, SqlArgs args, Action<ISqlRow> onRow, Action afterEach)
            {
                if (_db == IntPtr.Zero) throw new ObjectDisposedException(nameof(NativeConnection));
                var bytes = Utf8Z(sql);
                var buffer = Marshal.AllocHGlobal(bytes.Length);
                try
                {
                    Marshal.Copy(bytes, 0, buffer, bytes.Length);
                    var cursor = buffer;
                    var end = buffer + bytes.Length - 1;
                    while (cursor.ToInt64() < end.ToInt64())
                    {
                        var remaining = (int)(end.ToInt64() - cursor.ToInt64());
                        var rc = _api.prepare_v2(_db, cursor, remaining, out var stmt, out var tail);
                        if (rc != SQLITE_OK) throw new InvalidOperationException("SQLite prepare failed: " + ErrMsg());
                        if (stmt == IntPtr.Zero) break; // whitespace / comment only
                        try
                        {
                            Bind(stmt, args);
                            var row = new Row(_api, stmt);
                            while (true)
                            {
                                rc = _api.step(stmt);
                                if (rc == SQLITE_ROW) { onRow?.Invoke(row); continue; }
                                if (rc == SQLITE_DONE) break;
                                throw new InvalidOperationException("SQLite step failed: " + ErrMsg());
                            }

                            afterEach?.Invoke();
                        }
                        finally
                        {
                            _api.finalize(stmt);
                        }

                        cursor = tail;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }

            private void Bind(IntPtr stmt, SqlArgs args)
            {
                if (args == null || args.Count == 0) return;
                foreach (var kv in args)
                {
                    var idx = _api.bind_parameter_index(stmt, Utf8Z(kv.Key));
                    if (idx == 0) continue; // parameter not used by this statement
                    var v = SqlArgs.Normalise(kv.Value);
                    int rc;
                    switch (v)
                    {
                        case null: rc = _api.bind_null(stmt, idx); break;
                        case long l: rc = _api.bind_int64(stmt, idx, l); break;
                        case double d: rc = _api.bind_double(stmt, idx, d); break;
                        default:
                            var b = Encoding.UTF8.GetBytes((string)v);
                            rc = _api.bind_text(stmt, idx, b, b.Length, Transient);
                            break;
                    }

                    if (rc != SQLITE_OK) throw new InvalidOperationException("SQLite bind failed: " + ErrMsg());
                }
            }

            private string ErrMsg() => PtrToUtf8(_api.errmsg(_db), -1);

            public void Dispose()
            {
                if (_db != IntPtr.Zero)
                {
                    _api.close_v2(_db);
                    _db = IntPtr.Zero;
                }
            }

            private sealed class Row : ISqlRow
            {
                private readonly NativeApi _api;
                private readonly IntPtr _stmt;

                public Row(NativeApi api, IntPtr stmt)
                {
                    _api = api;
                    _stmt = stmt;
                }

                public int FieldCount => _api.column_count(_stmt);

                public int Type(int i) => _api.column_type(_stmt, i);

                public string GetName(int ordinal) => PtrToUtf8(_api.column_name(_stmt, ordinal), -1);

                public bool IsNull(int ordinal) => _api.column_type(_stmt, ordinal) == SQLITE_NULL;

                public long GetInt64(int ordinal) => _api.column_int64(_stmt, ordinal);

                public double GetDouble(int ordinal) => _api.column_double(_stmt, ordinal);

                public string GetString(int ordinal)
                {
                    var p = _api.column_text(_stmt, ordinal);
                    if (p == IntPtr.Zero) return null;
                    return PtrToUtf8(p, _api.column_bytes(_stmt, ordinal));
                }
            }
        }

        private static byte[] Utf8Z(string s)
        {
            var count = Encoding.UTF8.GetByteCount(s);
            var b = new byte[count + 1];
            Encoding.UTF8.GetBytes(s, 0, s.Length, b, 0);
            return b;
        }

        private static string PtrToUtf8(IntPtr p, int length)
        {
            if (p == IntPtr.Zero) return null;
            if (length < 0)
            {
                length = 0;
                while (Marshal.ReadByte(p, length) != 0) length++;
            }

            if (length == 0) return string.Empty;
            var buf = new byte[length];
            Marshal.Copy(p, buf, 0, length);
            return Encoding.UTF8.GetString(buf);
        }

        // ---------------------------------------------------------------------------------
        // Native function table, resolved at runtime with NativeLibrary (.NET Core 3+/5+).
        // ---------------------------------------------------------------------------------
#pragma warning disable SA1300, IDE1006 // native names
        internal sealed class NativeApi
        {
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int D_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int D_db(IntPtr db);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int D_busy(IntPtr db, int ms);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int D_prepare(IntPtr db, IntPtr sql, int nByte, out IntPtr stmt, out IntPtr tail);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int D_stmt(IntPtr stmt);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int D_pindex(IntPtr stmt, byte[] name);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int D_bind_i64(IntPtr stmt, int i, long v);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int D_bind_dbl(IntPtr stmt, int i, double v);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int D_bind_text(IntPtr stmt, int i, byte[] v, int n, IntPtr destructor);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int D_bind_null(IntPtr stmt, int i);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int D_col_int(IntPtr stmt, int i);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate long D_col_i64(IntPtr stmt, int i);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate double D_col_dbl(IntPtr stmt, int i);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate IntPtr D_col_ptr(IntPtr stmt, int i);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate IntPtr D_errmsg(IntPtr db);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate IntPtr D_version();

            public D_open_v2 open_v2;
            public D_db close_v2;
            public D_db changes;
            public D_busy busy_timeout;
            public D_prepare prepare_v2;
            public D_stmt step;
            public D_stmt finalize;
            public D_stmt column_count;
            public D_pindex bind_parameter_index;
            public D_bind_i64 bind_int64;
            public D_bind_dbl bind_double;
            public D_bind_text bind_text;
            public D_bind_null bind_null;
            public D_col_int column_type;
            public D_col_int column_bytes;
            public D_col_i64 column_int64;
            public D_col_dbl column_double;
            public D_col_ptr column_text;
            public D_col_ptr column_name;
            public D_errmsg errmsg;

            public string LibraryName { get; private set; }

            public string Version { get; private set; }

            public static NativeApi Load(IEnumerable<string> extraDirs)
            {
                var nativeLibrary = Type.GetType("System.Runtime.InteropServices.NativeLibrary, System.Runtime.InteropServices", false)
                    ?? typeof(Marshal).Assembly.GetType("System.Runtime.InteropServices.NativeLibrary", false);
                if (nativeLibrary == null)
                {
                    throw new PlatformNotSupportedException("System.Runtime.InteropServices.NativeLibrary is unavailable; a .NET Core 3.0+ runtime is required.");
                }

                var tryLoad = nativeLibrary.GetMethod("TryLoad", new[] { typeof(string), typeof(IntPtr).MakeByRefType() });
                var tryExport = nativeLibrary.GetMethod("TryGetExport", new[] { typeof(IntPtr), typeof(string), typeof(IntPtr).MakeByRefType() });

                var tried = new List<string>();
                foreach (var candidate in Candidates(extraDirs))
                {
                    tried.Add(candidate);
                    var loadArgs = new object[] { candidate, IntPtr.Zero };
                    if (!(bool)tryLoad.Invoke(null, loadArgs)) continue;
                    var handle = (IntPtr)loadArgs[1];

                    IntPtr Export(string name)
                    {
                        var a = new object[] { handle, name, IntPtr.Zero };
                        return (bool)tryExport.Invoke(null, a) ? (IntPtr)a[2] : IntPtr.Zero;
                    }

                    if (Export("sqlite3_open_v2") == IntPtr.Zero) continue;
                    var api = new NativeApi { LibraryName = candidate };
                    T F<T>(string name) where T : class
                    {
                        var p = Export(name);
                        if (p == IntPtr.Zero) throw new EntryPointNotFoundException(name + " not found in " + candidate);
                        return (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T));
                    }

                    api.open_v2 = F<D_open_v2>("sqlite3_open_v2");
                    api.close_v2 = F<D_db>("sqlite3_close_v2");
                    api.changes = F<D_db>("sqlite3_changes");
                    api.busy_timeout = F<D_busy>("sqlite3_busy_timeout");
                    api.prepare_v2 = F<D_prepare>("sqlite3_prepare_v2");
                    api.step = F<D_stmt>("sqlite3_step");
                    api.finalize = F<D_stmt>("sqlite3_finalize");
                    api.column_count = F<D_stmt>("sqlite3_column_count");
                    api.bind_parameter_index = F<D_pindex>("sqlite3_bind_parameter_index");
                    api.bind_int64 = F<D_bind_i64>("sqlite3_bind_int64");
                    api.bind_double = F<D_bind_dbl>("sqlite3_bind_double");
                    api.bind_text = F<D_bind_text>("sqlite3_bind_text");
                    api.bind_null = F<D_bind_null>("sqlite3_bind_null");
                    api.column_type = F<D_col_int>("sqlite3_column_type");
                    api.column_bytes = F<D_col_int>("sqlite3_column_bytes");
                    api.column_int64 = F<D_col_i64>("sqlite3_column_int64");
                    api.column_double = F<D_col_dbl>("sqlite3_column_double");
                    api.column_text = F<D_col_ptr>("sqlite3_column_text");
                    api.column_name = F<D_col_ptr>("sqlite3_column_name");
                    api.errmsg = F<D_errmsg>("sqlite3_errmsg");
                    var ver = F<D_version>("sqlite3_libversion");
                    api.Version = PtrToUtf8(ver(), -1);
                    return api;
                }

                throw new DllNotFoundException("No usable native SQLite library found. Tried: " + string.Join(", ", tried));
            }

            private static IEnumerable<string> Candidates(IEnumerable<string> extraDirs)
            {
                var names = new List<string>();
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    names.AddRange(new[] { "e_sqlite3.dll", "sqlite3.dll" });
                }
                else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                {
                    names.AddRange(new[] { "libe_sqlite3.dylib", "libsqlite3.dylib", "libsqlite3.0.dylib" });
                }
                else
                {
                    names.AddRange(new[] { "libe_sqlite3.so", "libsqlite3.so.0", "libsqlite3.so" });
                }

                var dirs = new List<string>();
                if (extraDirs != null) dirs.AddRange(extraDirs);
                var baseDir = AppContext.BaseDirectory;
                if (!string.IsNullOrEmpty(baseDir))
                {
                    dirs.Add(baseDir);
                    dirs.Add(Path.Combine(baseDir, "..", "lib"));
                    dirs.Add(Path.Combine(baseDir, "lib"));
                    var rid = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
                    var os = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "win" : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "osx" : "linux";
                    dirs.Add(Path.Combine(baseDir, "runtimes", os + "-" + rid, "native"));
                }

                try
                {
                    var main = Assembly.GetEntryAssembly()?.Location;
                    if (!string.IsNullOrEmpty(main)) dirs.Add(Path.GetDirectoryName(main));
                }
                catch
                {
                    // ignore
                }

                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var d in dirs)
                {
                    if (string.IsNullOrEmpty(d)) continue;
                    foreach (var n in names)
                    {
                        string full;
                        try { full = Path.GetFullPath(Path.Combine(d, n)); } catch { continue; }
                        if (File.Exists(full) && seen.Add(full)) yield return full;
                    }
                }

                // Fall back to the OS loader search path.
                foreach (var n in names) if (seen.Add(n)) yield return n;
                foreach (var n in new[] { "e_sqlite3", "sqlite3", "winsqlite3" }) if (seen.Add(n)) yield return n;
                if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) yield return "/usr/lib/libsqlite3.dylib";
            }
        }
#pragma warning restore SA1300, IDE1006
    }
}
