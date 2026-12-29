using System.Security.Cryptography;

namespace Wice.Utilities;

/// <summary>
/// Utility helpers for common I/O scenarios:
/// - Safe file and directory operations that handle sharing violations and read-only attributes.
/// - Extraction of embedded assembly resources to disk with deterministic naming.
/// - Retry wrappers for <see cref="System.IO.IOException"/> sharing violations.
/// - Native DLL loading support (for non-.NET Framework targets).
/// </summary>
public static partial class IOUtilities
{
    /// <summary>
    /// The default number of retries performed by <see cref="WrapSharingViolations(System.Action, WrapSharingViolationsExceptionsCallback?, int, int)"/>
    /// and <see cref="WrapSharingViolations{T}(System.Func{T}, WrapSharingViolationsExceptionsCallback?, int, int)"/> when a sharing violation occurs.
    /// </summary>
    public const int DefaultWrapSharingViolationsRetryCount = 10;

    /// <summary>
    /// The default delay, in milliseconds, to wait between retries when handling sharing violations.
    /// </summary>
    public const int DefaultWrapSharingViolationsWaitTime = 100;

    /// <summary>
    /// Extracts an embedded resource from the calling assembly to the specified directory and returns the extracted file path.
    /// </summary>
    /// <param name="directoryPath">Destination directory where the resource should be extracted.</param>
    /// <param name="name">The full manifest resource name as present in the assembly.</param>
    /// <returns>The full path of the extracted file on disk.</returns>
    public static string ExtractAssemblyResource(string directoryPath, string name) => ExtractAssemblyResource(Assembly.GetCallingAssembly(), directoryPath, name);

    /// <summary>
    /// Extracts an embedded resource from the provided <paramref name="assembly"/> to the specified directory and returns the extracted file path.
    /// </summary>
    /// <param name="assembly">The assembly containing the embedded resource. If null, the calling assembly is used.</param>
    /// <param name="directoryPath">Destination directory where the resource should be extracted.</param>
    /// <param name="name">The full manifest resource name as present in the assembly.</param>
    /// <returns>The full path of the extracted file on disk.</returns>
    public static string ExtractAssemblyResource(Assembly assembly, string directoryPath, string name)
    {
        ExceptionExtensions.ThrowIfNull(name, nameof(name));
        ExceptionExtensions.ThrowIfNull(directoryPath, nameof(directoryPath));
        assembly ??= Assembly.GetCallingAssembly();
        var guid = (assembly.FullName + "\0" + name).ComputeGuidHash();
        var location = System.IO.Path.Combine(directoryPath, guid.ToString("N") + System.IO.Path.GetExtension(name));
        if (!FileExists(location))
        {
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream == null)
                throw new WiceException("0001: Cannot find stream '" + name + "' in assembly '" + assembly.FullName + "'.");

            WrapSharingViolations(() =>
            {
                FileEnsureDirectory(location);
                using var file = File.Create(location);
                stream.CopyTo(file);
            });
        }
        return location;
    }

    /// <summary>
    /// Ensures that the specified directory exists, creating it if necessary.
    /// </summary>
    /// <param name="directoryPath">The target directory path. Relative paths are resolved to full paths.</param>
    /// <returns>
    /// True if the directory was created; false if it already existed.
    /// </returns>
    public static bool EnsureDirectory(string directoryPath)
    {
        ExceptionExtensions.ThrowIfNull(directoryPath, nameof(directoryPath));
        if (!System.IO.Path.IsPathRooted(directoryPath))
        {
            directoryPath = System.IO.Path.GetFullPath(directoryPath);
        }

        if (DirectoryExists(directoryPath))
            return false;

        Directory.CreateDirectory(directoryPath);
        return true;
    }

    /// <summary>
    /// Ensures that the directory containing the specified file path exists, creating it if necessary.
    /// </summary>
    /// <param name="filePath">The full path of a file whose parent directory must exist.</param>
    /// <param name="throwOnError">If true, exceptions are propagated; otherwise, returns false on failure.</param>
    /// <returns>
    /// True if the directory was created or if it already existed; false if not directory part could be determined or an error occurred with <paramref name="throwOnError"/> set to false.
    /// </returns>
    public static bool FileEnsureDirectory(string filePath, bool throwOnError = true)
    {
        ExceptionExtensions.ThrowIfNull(filePath, nameof(filePath));
        if (!System.IO.Path.IsPathRooted(filePath))
        {
            filePath = System.IO.Path.GetFullPath(filePath);
        }

        var dir = System.IO.Path.GetDirectoryName(filePath);
        if (dir == null)
            return false;

        if (DirectoryExists(dir))
            return true;

        try
        {
            Directory.CreateDirectory(dir);
            return true;
        }
        catch
        {
            if (throwOnError)
                throw;

            return false;
        }
    }

    /// <summary>
    /// Moves a file to a new location, optionally removing read-only protection from the destination if it exists,
    /// and optionally swallowing errors.
    /// </summary>
    /// <param name="source">The source file to move.</param>
    /// <param name="destination">The destination file path.</param>
    /// <param name="unprotect">If true, removes <see cref="System.IO.FileAttributes.ReadOnly"/> from an existing destination file before deletion.</param>
    /// <param name="throwOnError">If true, exceptions are propagated; otherwise, returns false on failure.</param>
    /// <returns>True if the move succeeded; otherwise false when <paramref name="throwOnError"/> is false.</returns>
    public static bool FileMove(string source, string destination, bool unprotect = true, bool throwOnError = true)
    {
        ExceptionExtensions.ThrowIfNull(source, nameof(source));
        ExceptionExtensions.ThrowIfNull(destination, nameof(destination));
        FileDelete(destination, unprotect, throwOnError);
        FileEnsureDirectory(destination);

        if (throwOnError)
        {
            File.Move(source, destination);
        }
        else
        {
            try
            {
                File.Move(source, destination);
            }
            catch
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Determines whether two file paths are equivalent, optionally normalizing them to their absolute forms before
    /// comparison.
    /// </summary>
    /// <param name="path1">The first file path to compare. This parameter cannot be null.</param>
    /// <param name="path2">The second file path to compare. This parameter cannot be null.</param>
    /// <param name="normalize">Specifies whether to normalize the paths to their absolute forms before comparison. The default value is <see
    /// langword="true"/>.</param>
    /// <returns>true if the two paths are equivalent; otherwise, false.</returns>
    public static bool PathIsEqual(string path1, string path2, bool normalize = true)
    {
        ExceptionExtensions.ThrowIfNull(path1, nameof(path1));
        ExceptionExtensions.ThrowIfNull(path2, nameof(path2));
        if (normalize)
        {
            path1 = System.IO.Path.GetFullPath(path1);
            path2 = System.IO.Path.GetFullPath(path2);
        }

        return path1.EqualsIgnoreCase(path2);
    }

    /// <summary>
    /// Copies a file from the specified source path to the destination path, optionally deleting the destination file
    /// if it exists.
    /// </summary>
    /// <param name="source">The path of the source file to be copied. This parameter cannot be null.</param>
    /// <param name="destination">The path where the file will be copied to. This parameter cannot be null.</param>
    /// <param name="unprotect">Indicates whether to delete the destination file before copying if it exists. Defaults to <see
    /// langword="true"/>.</param>
    /// <param name="throwOnError">Specifies whether to throw an exception on error. If <see langword="false"/>, the method returns <see
    /// langword="false"/> instead of throwing an exception. Defaults to <see langword="true"/>.</param>
    /// <returns>true if the file was successfully copied; otherwise, false.</returns>
    public static bool FileOverwrite(string source, string destination, bool unprotect = true, bool throwOnError = true)
    {
        ExceptionExtensions.ThrowIfNull(source, nameof(source));
        ExceptionExtensions.ThrowIfNull(destination, nameof(destination));
        if (PathIsEqual(source, destination))
            return false;

        if (!throwOnError && !FileExists(source))
            return false;

        if (!FileEnsureDirectory(destination, throwOnError))
            return false;

        if (unprotect)
        {
            // we delete the target only if we can write to its directory
            if (DirectoryCheckCanWrite(System.IO.Path.GetDirectoryName(destination)!))
            {
                FileDelete(destination, unprotect, throwOnError);
            }
        }

        if (throwOnError)
        {
            File.Copy(source, destination, true);
        }
        else
        {
            try
            {
                File.Copy(source, destination, true);
            }
            catch
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Determines whether the specified directory is writable by attempting to create and delete a temporary file
    /// within it.
    /// </summary>
    /// <param name="directoryPath">The path of the directory to check for write access. This parameter cannot be null and must reference an
    /// existing directory.</param>
    /// <returns>true if the directory is writable; otherwise, false.</returns>
    public static bool DirectoryCheckCanWrite(string directoryPath)
    {
        ExceptionExtensions.ThrowIfNull(directoryPath, nameof(directoryPath));
        if (!DirectoryExists(directoryPath))
            return false;

        var guid = "temp" + Guid.NewGuid().ToString("N") + ".txt";
        var path = System.IO.Path.Combine(directoryPath, guid);
        try
        {
            File.WriteAllText(path, "This file was created for temporary actions but you can now safely delete it.");
        }
        catch
        {
            return false;
        }

        FileDelete(path, false, false);
        return true;
    }

    /// <summary>
    /// Deletes a file if it exists, optionally removing read-only protection and optionally swallowing errors.
    /// </summary>
    /// <param name="filePath">The file path to delete.</param>
    /// <param name="unprotect">If true, removes <see cref="System.IO.FileAttributes.ReadOnly"/> before deletion.</param>
    /// <param name="throwOnError">If true, exceptions are propagated; otherwise, returns false on failure.</param>
    /// <returns>True if the file existed and was deleted; false if it did not exist or deletion failed with <paramref name="throwOnError"/> set to false.</returns>
    public static bool FileDelete(string filePath, bool unprotect = true, bool throwOnError = true)
    {
        ExceptionExtensions.ThrowIfNull(filePath, nameof(filePath));
        if (!FileExists(filePath))
            return false;

        if (throwOnError)
        {
            Delete();
        }
        else
        {
            try
            {
                Delete();
            }
            catch
            {
                return false;
            }
        }

        void Delete()
        {
            var attributes = File.GetAttributes(filePath);
            if (attributes.HasFlag(FileAttributes.ReadOnly) && unprotect)
            {
                File.SetAttributes(filePath, attributes & ~FileAttributes.ReadOnly);
            }

            File.Delete(filePath);
        }
        return true;
    }

    /// <summary>
    /// Safely determines whether a file exists at the specified path, returning false if any exception occurs.
    /// </summary>
    /// <param name="path">The file path to check.</param>
    /// <returns>True if the file exists; otherwise, false.</returns>
    public static bool FileExists(string path)
    {
        if (path == null)
            return false;

        try
        {
            return File.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Safely determines whether a directory exists at the specified path, returning false if any exception occurs.
    /// </summary>
    /// <param name="path">The directory path to check.</param>
    /// <returns>True if the directory exists; otherwise, false.</returns>
    public static bool DirectoryExists(string path)
    {
        if (path == null)
            return false;

        try
        {
            return Directory.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Callback invoked when a sharing violation occurs during <see cref="WrapSharingViolations(System.Action, WrapSharingViolationsExceptionsCallback?, int, int)"/>
    /// or <see cref="WrapSharingViolations{T}(System.Func{T}, WrapSharingViolationsExceptionsCallback?, int, int)"/>.
    /// </summary>
    /// <param name="exception">The encountered <see cref="System.IO.IOException"/>.</param>
    /// <param name="retryCount">The current retry index (0-based).</param>
    /// <param name="maxRetryCount">The total number of allowed retries.</param>
    /// <param name="waitTime">The delay in milliseconds before the next retry if waiting.</param>
    /// <returns>
    /// True to wait <paramref name="waitTime"/> and retry; false to retry immediately without waiting.
    /// </returns>
    public delegate bool WrapSharingViolationsExceptionsCallback(IOException exception, int retryCount, int maxRetryCount, int waitTime);

    /// <summary>
    /// Executes an action and retries on <see cref="System.IO.IOException"/> sharing violations using a fixed delay.
    /// </summary>
    /// <param name="action">The action to execute.</param>
    /// <param name="exceptionsCallback">Optional callback invoked on each sharing violation; can influence waiting strategy.</param>
    /// <param name="maxRetryCount">Maximum number of attempts before the exception is rethrown.</param>
    /// <param name="waitTime">Delay in milliseconds between retries when waiting.</param>
    public static void WrapSharingViolations(Action action, WrapSharingViolationsExceptionsCallback? exceptionsCallback = null, int maxRetryCount = DefaultWrapSharingViolationsRetryCount, int waitTime = DefaultWrapSharingViolationsWaitTime)
    {
        ExceptionExtensions.ThrowIfNull(action, nameof(action));
        for (var i = 0; i < maxRetryCount; i++)
        {
            try
            {
                action();
                return;
            }
            catch (IOException ioe)
            {
                if (IsSharingViolation(ioe) && i < (maxRetryCount - 1))
                {
                    var wait = true;
                    if (exceptionsCallback != null)
                    {
                        wait = exceptionsCallback(ioe, i, maxRetryCount, waitTime);
                    }

                    if (wait)
                    {
                        Thread.Sleep(waitTime);
                    }
                }
                else
                {
                    throw;
                }
            }
        }
    }

    /// <summary>
    /// Executes a function and retries on <see cref="System.IO.IOException"/> sharing violations using a fixed delay.
    /// </summary>
    /// <typeparam name="T">The return type of the function.</typeparam>
    /// <param name="func">The function to execute.</param>
    /// <param name="exceptionsCallback">Optional callback invoked on each sharing violation; can influence waiting strategy.</param>
    /// <param name="maxRetryCount">Maximum number of attempts before the exception is rethrown.</param>
    /// <param name="waitTime">Delay in milliseconds between retries when waiting.</param>
    /// <returns>The value returned by <paramref name="func"/> when successful.</returns>
    public static T? WrapSharingViolations<T>(Func<T> func, WrapSharingViolationsExceptionsCallback? exceptionsCallback = null, int maxRetryCount = DefaultWrapSharingViolationsRetryCount, int waitTime = DefaultWrapSharingViolationsWaitTime)
    {
        ExceptionExtensions.ThrowIfNull(func, nameof(func));
        for (var i = 0; i < maxRetryCount; i++)
        {
            try
            {
                return func();
            }
            catch (IOException ioe)
            {
                if (IsSharingViolation(ioe) && i < (maxRetryCount - 1))
                {
                    var wait = true;
                    if (exceptionsCallback != null)
                    {
                        wait = exceptionsCallback(ioe, i, maxRetryCount, waitTime);
                    }

                    if (wait)
                    {
                        Thread.Sleep(waitTime);
                    }
                }
                else
                {
                    throw;
                }
            }
        }
        return default;
    }

    /// <summary>
    /// Determines whether the specified <see cref="System.IO.IOException"/> represents a Windows sharing violation.
    /// </summary>
    /// <param name="exception">The exception to inspect.</param>
    /// <returns>True if the exception is a sharing violation; otherwise, false.</returns>
    public static bool IsSharingViolation(IOException exception)
    {
        ExceptionExtensions.ThrowIfNull(exception, nameof(exception));
        const int ERROR_SHARING_VIOLATION = unchecked((int)0x80070020);
        return exception.HResult == ERROR_SHARING_VIOLATION;
    }

#if !NETFRAMEWORK
    private const uint ERROR_MOD_NOT_FOUND = 0x8007007E;

    private static readonly ConcurrentDictionary<string, HRESULT> _initialized = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Ensures that a native DLL is loaded into the current process, optionally extracting it from an assembly's embedded resources.
    /// </summary>
    /// <param name="nativeDllName">The base name of the native DLL without extension (e.g., "foo" for "foo.dll").</param>
    /// <param name="assembly">
    /// Optional assembly to probe for embedded native DLL resources when the DLL is not present on disk.
    /// </param>
    /// <param name="throwOnError">
    /// If true, throws when loading fails or when the module was not found; otherwise, returns the failing <see cref="HRESULT"/>.
    /// </param>
    /// <returns>An <see cref="HRESULT"/> indicating success (<c>S_OK</c>) or failure.</returns>
    public static HRESULT EnsureNativeDllLoaded(string nativeDllName, Assembly? assembly = null, bool throwOnError = true)
    {
        if (!_initialized.TryGetValue(nativeDllName, out var hr))
        {
            hr = EnsureNativeDllLoaded(nativeDllName, assembly);
            if (hr == ERROR_MOD_NOT_FOUND && throwOnError)
                throw new Exception($"Cannot load {nativeDllName}.dll. Make sure it's present in the current's process path.");

            hr.ThrowOnError(throwOnError);
            _initialized[nativeDllName] = hr;
        }
        return hr;
    }

    private static unsafe HRESULT EnsureNativeDllLoaded(string nativeDllName, Assembly? assembly)
    {
        HMODULE h;
        if (assembly != null)
        {
            var asmPath = GetDllPathFromAssemblyResources(assembly, nativeDllName);
            if (asmPath != null)
            {
                fixed (char* pAsmPath = asmPath)
                {
                    h = Functions.LoadLibraryW(new PWSTR(pAsmPath));
                }
                if (h.Value != 0)
                    return Constants.S_OK;

                return Marshal.GetHRForLastWin32Error();
            }
        }

        string? firstPath = null;
        foreach (var path in GetPossiblePaths(nativeDllName))
        {
            firstPath ??= path;
            fixed (char* pPath = path)
            {
                h = Functions.LoadLibraryW(new PWSTR(pPath));
            }
            if (h.Value != 0)
                return Constants.S_OK;
        }

        if (firstPath == null)
            return ERROR_MOD_NOT_FOUND;

        fixed (char* pFirstPath = firstPath)
        {
            h = Functions.LoadLibraryW(new PWSTR(pFirstPath));
        }
        if (h.Value != 0)
            return Constants.S_OK;

        return Marshal.GetHRForLastWin32Error();
    }

    private static IEnumerable<string> GetPossiblePaths(string nativeDllName)
    {
        if (Environment.ProcessPath == null)
            yield break;

        var processDir = System.IO.Path.GetDirectoryName(Environment.ProcessPath);
        if (processDir == null)
            yield break;

        var name = nativeDllName + ".dll";
        var path = System.IO.Path.Combine(processDir, name);
        if (File.Exists(path))
            yield return path;

        var arch = RuntimeInformation.ProcessArchitecture;
        switch (arch)
        {
            case Architecture.Arm64:
            case Architecture.X64:
            case Architecture.X86:
                path = System.IO.Path.Combine(processDir, "runtimes", "win-" + arch.ToString().ToLowerInvariant(), "native", name);
                if (File.Exists(path))
                    yield return path;

                break;
        }
    }

    private static string? GetDllPathFromAssemblyResources(Assembly assembly, string nativeDllName)
    {
        var arch = RuntimeInformation.ProcessArchitecture.ToString();
        var names = assembly.GetManifestResourceNames();

        var dllName = nativeDllName + ".dll";
        // first check with arch
        var name = names.FirstOrDefault(n => n.Contains(arch, StringComparison.OrdinalIgnoreCase) && n.EndsWith(dllName, StringComparison.OrdinalIgnoreCase));
        if (name == null)
        {
            // fallback to any that's not arch specific
            var allArchs = new[] { "x86", "x64", "arm64" };
            name = names.FirstOrDefault(n => allArchs.All(a => !n.Contains(a, StringComparison.OrdinalIgnoreCase)) && n.EndsWith(dllName, StringComparison.OrdinalIgnoreCase));
        }
        if (name == null)
            return null;

        // come up with some local unique temp dir
        var key = $"{assembly.FullName}, {name}";
        var id = new Guid(MD5.HashData(Encoding.UTF8.GetBytes(key)));
        var tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), id.ToString(), dllName);
        using var stream = assembly.GetManifestResourceStream(name);
        if (stream == null || stream.Length < 512) // bug of some sort
            return null;

        var fi = new FileInfo(tempPath);
        if (!fi.Exists || fi.Length != stream.Length)
        {
            var dir = System.IO.Path.GetDirectoryName(tempPath)!;
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var stagingPath = System.IO.Path.Combine(dir, dllName + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var file = new FileStream(stagingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.CopyTo(file);
                }

                try
                {
                    File.Move(stagingPath, tempPath, overwrite: true);
                }
                catch (IOException)
                {
                    // Another process likely extracted or loaded tempPath concurrently.
                    if (!File.Exists(tempPath))
                        throw;
                }
                catch (UnauthorizedAccessException)
                {
                    if (!File.Exists(tempPath))
                        throw;
                }
            }
            finally
            {
                FileDelete(stagingPath, false, false);
            }
        }
        return tempPath;
    }
#endif
}
