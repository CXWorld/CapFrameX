namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// Platform port for the files and folders that are the user's: with whose rights the service touches them, and which of them it
/// takes from a client.
/// </summary>
/// <remarks>
/// <para>
/// On Windows the service is an administrator and the user's programs are not. They can change every folder the service keeps its files
/// in, and the database that says where a capture lies. So a name is no protection: what lies behind it may be another one
/// a moment later. The service does what it does there as the user, who can then do nothing by it that he could not do himself
/// (Windows service plan 4, rule 9). Where the service runs as the user anyway, there is nothing to do.
/// </para>
/// <para>Shared code does not call this itself: <see cref="UserFiles"/> does, and is the only way it touches a file.</para>
/// </remarks>
public interface IUserFileAccess
{
    /// <summary>Does something to a file or folder with the rights that are due there.</summary>
    /// <param name="path">The file or folder.</param>
    /// <param name="work">What to do. It must not start anything that goes on after it: that would have the same rights.</param>
    /// <typeparam name="T">What comes of it.</typeparam>
    T Use<T>(string path, Func<T> work);

    /// <summary>The same for work that waits.</summary>
    /// <param name="path">The file or folder.</param>
    /// <param name="work">What to do.</param>
    /// <typeparam name="T">What comes of it.</typeparam>
    Task<T> UseAsync<T>(string path, Func<Task<T>> work);

    /// <summary>The one way to write a path that a client sent. What is checked afterwards is this, and so is what is used.</summary>
    /// <param name="text">What the client sent.</param>
    /// <returns>The full path, with no <c>..</c> left in it.</returns>
    /// <exception cref="RefusedPathException">It names no file or folder, or not one alone.</exception>
    string Read(string text);

    /// <summary>Why a folder cannot be one the service keeps files in; <c>null</c> where it can.</summary>
    /// <param name="folder">The folder, from <see cref="Read"/>. It need not exist.</param>
    /// <returns>The rest of a sentence that begins with the folder.</returns>
    string? WhyNoDataFolder(string folder);
}

/// <summary>A path a client sent was not taken. The message is for the user.</summary>
/// <param name="message">Which one, and why.</param>
public sealed class RefusedPathException(string message) : Exception(message);

/// <summary>For a service that runs as the user himself, as the one on Linux does: its own rights are his.</summary>
public sealed class OwnFileAccess : IUserFileAccess
{
    /// <inheritdoc />
    public T Use<T>(string path, Func<T> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        return work();
    }

    /// <inheritdoc />
    public Task<T> UseAsync<T>(string path, Func<Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        return work();
    }

    /// <inheritdoc />
    public string Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Contains('\0', StringComparison.Ordinal) || !Path.IsPathFullyQualified(text))
        {
            throw new RefusedPathException($"'{text.Replace("\0", string.Empty, StringComparison.Ordinal)}' is not an absolute path.");
        }

        return Path.GetFullPath(text);
    }

    /// <inheritdoc />
    public string? WhyNoDataFolder(string folder) => null;
}
