namespace WanderLock.Windows.CredentialProvider;

/// <summary>The user who locked the session: the only one this provider signs in.</summary>
/// <param name="Sid">The security identifier, as text ("S-1-5-21-…").</param>
/// <param name="Domain">The domain, the computer name for a local account, or "MicrosoftAccount".</param>
/// <param name="Name">The user name, or the email address of a Microsoft account.</param>
internal sealed record LockedUser(string Sid, string Domain, string Name)
{
    /// <summary>
    /// From LogonUI's qualified user name (<c>PKEY_Identity_QualifiedUserName</c>), "domain\name"; a bare name or
    /// <c>.\name</c> is a local account, whose domain is the computer name.
    /// </summary>
    public static LockedUser FromQualifiedName(string sid, string qualifiedName, string computerName)
    {
        ArgumentException.ThrowIfNullOrEmpty(sid);
        ArgumentException.ThrowIfNullOrEmpty(qualifiedName);
        var slash = qualifiedName.IndexOf('\\');
        if (slash < 0)
            return new LockedUser(sid, computerName, qualifiedName);
        var domain = qualifiedName[..slash];
        return new LockedUser(sid, domain is "" or "." ? computerName : domain, qualifiedName[(slash + 1)..]);
    }
}
