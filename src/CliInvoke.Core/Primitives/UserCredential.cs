/*
    CliInvoke.Core
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.

    Based on Tyrrrz's CliWrap Credentials.cs
    https://github.com/Tyrrrz/CliWrap/blob/master/CliWrap/Credentials.c

     Constructor signature and field declarations from CliWrap licensed under the MIT License except where considered Copyright Fair Use by law.
     See THIRD_PARTY_NOTICES.txt for a full copy of the MIT LICENSE.
 */


using System.Security;

namespace CliInvoke.Core;

/// <summary>
///     A class to represent a User Credential to be used with ProcessPrimitives.
/// </summary>
public class UserCredential : IEquatable<UserCredential>, IDisposable
{
    /// <summary>
    ///     Instantiates the user credential with null values.
    /// </summary>
    public UserCredential()
    {
        // Public members carry platform attributes but are inert data flow; a platform guard here would silently drop caller-supplied values on other platforms.
#pragma warning disable CA1416
        Domain = null;
        UserName = null;
        Password = null;
        LoadUserProfile = null;
#pragma warning restore CA1416
    }

    /// <summary>
    ///     Instantiates user credential with the specified values.
    /// </summary>
    /// <param name="domain">The domain to be used.</param>
    /// <param name="username">The username to be used.</param>
    /// <param name="password">The password to be used.</param>
    /// <param name="loadUserProfile">Whether to load the user profile during Process creation.</param>
    public UserCredential(
        string? domain,
        string? username,
        SecureString? password,
        bool? loadUserProfile
    )
    {
        // Public members carry platform attributes but are inert data flow; a platform guard here would silently drop caller-supplied values on other platforms.
#pragma warning disable CA1416
        Domain = domain;
        UserName = username;
        Password = password;
        LoadUserProfile = loadUserProfile;
#pragma warning restore CA1416
    }

    /// <summary>
    ///     The domain to be used.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public string? Domain { get; }

    /// <summary>
    ///     The username to be used.
    /// </summary>
    public string? UserName { get; }

    /// <summary>
    ///     The password to be used.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public SecureString? Password { get; }

    /// <summary>
    ///     Whether to load the Windows User Profile.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public bool? LoadUserProfile { get; }

    /// <summary>
    ///     A null UserCredential instance.
    /// </summary>
    public static UserCredential Null { get; } = new(null, null, null, null);

    /// <summary>
    ///     Disposes of the Password SecureString and other UserCredential values.
    /// </summary>
    public void Dispose()
    {
        // Public members carry platform attributes but are inert data flow; a platform guard here would silently drop caller-supplied values on other platforms.
#pragma warning disable CA1416
        Password?.Dispose();
#pragma warning restore CA1416
    }

    /// <summary>
    ///     Determines whether the specified user credential is equal to the current user credential.
    /// </summary>
    /// <param name="other">The user credential to compare with the current user credential.</param>
    /// <returns>
    ///     True if the specified user credential is equal to the current user credential; false
    ///     otherwise.
    /// </returns>
    public bool Equals(UserCredential? other)
    {
        // Public members carry platform attributes but are inert data flow; a platform guard here would silently drop caller-supplied values on other platforms.
#pragma warning disable CA1416
        if (other is null)
            return false;

        bool domainEquality, passwordEquality, userNameEquality, loadProfileEquality;

        if (Domain is null || other.Domain is null)
            domainEquality = Domain is null && other.Domain is null;
        else
            domainEquality = Domain.Equals(other.Domain);

        if (Password is null || other.Password is null)
            passwordEquality = Password is null && other.Password is null;
        else
            passwordEquality = SecureStringEquals(Password, other.Password);

        if (UserName is null || other.UserName is null)
            userNameEquality = UserName is null && other.UserName is null;
        else
            userNameEquality = UserName.Equals(other.UserName);

        if (LoadUserProfile is null || other.LoadUserProfile is null)
            loadProfileEquality = LoadUserProfile is null && other.LoadUserProfile is null;
        else
            loadProfileEquality = LoadUserProfile == other.LoadUserProfile;
        
        return domainEquality &&
               userNameEquality &&
               passwordEquality &&
               loadProfileEquality;
    }

    /// <summary>
    ///     Determines whether one User Credential is equal to another.
    /// </summary>
    /// <param name="left">The first user credential to compare.</param>
    /// <param name="right">The second user credential to compare.</param>
    /// <returns>True if the two user credential objects are equal; false otherwise.</returns>
    /// <remarks>
    ///     Returns <see langword="true" /> when both operands are <see langword="null" />,
    ///     and <see langword="false" /> when exactly one operand is <see langword="null" />,
    ///     following the standard reference-equality convention.
    /// </remarks>
    public static bool Equals(UserCredential? left, UserCredential? right)
    {
        if (left is null && right is null)
            return true;

        if (left is null || right is null)
            return false;

        return left.Equals(right);
    }

    /// <summary>
    ///     Determines whether the specified object is equal to the current user credential.
    /// </summary>
    /// <param name="obj">The object to compare with the current user credential.</param>
    /// <returns>True if the specified object is equal to the current user credential; false otherwise.</returns>
    public override bool Equals(object? obj)
    {
        if (obj is UserCredential other)
            return Equals(this, other);

        return false;
    }

    /// <summary>
    ///     Returns the hash code for the current user credential.
    /// </summary>
    /// <remarks>
    ///     The hash includes <see cref="Domain"/>, <see cref="UserName"/>, and
    ///     <see cref="LoadUserProfile"/> only. <see cref="Password"/> participates in
    ///     <see cref="Equals(UserCredential?)"/> content comparison but is intentionally
    ///     excluded from the hash code to avoid unwrapping or hashing secret material.
    ///     Distinct passwords with the same user and domain may share the same hash code.
    /// </remarks>
    /// <returns>The hash code for the current user credential.</returns>
    public override int GetHashCode()
    {
        // Public members carry platform attributes but are inert data flow; a platform guard here would silently drop caller-supplied values on other platforms.
#pragma warning disable CA1416
        // If all non-secret fields are null, return a consistent hash code
        if (Domain is null && UserName is null && LoadUserProfile is null)
            return 0;

        HashCode hash = new HashCode();
        hash.Add(Domain, StringComparer.Ordinal);
        hash.Add(UserName, StringComparer.Ordinal);
        hash.Add(LoadUserProfile);
        return hash.ToHashCode();
#pragma warning restore CA1416
    }

    /// <summary>
    ///     Compares two <see cref="SecureString"/> instances for content equality without exposing
    ///     the plaintext. Used by <see cref="Equals(UserCredential?)"/> because
    ///     <see cref="SecureString"/> does not override equality (reference equality would be wrong).
    /// </summary>
    private static bool SecureStringEquals(SecureString left, SecureString right)
    {
        if (left.Length != right.Length)
            return false;

        nint leftPtr = IntPtr.Zero;
        nint rightPtr = IntPtr.Zero;

        try
        {
            leftPtr = System.Runtime.InteropServices.Marshal.SecureStringToBSTR(left);
            rightPtr = System.Runtime.InteropServices.Marshal.SecureStringToBSTR(right);

            int length = left.Length * 2; // UTF-16 code units

            for (int i = 0; i < length; i++)
            {
                if (System.Runtime.InteropServices.Marshal.ReadByte(leftPtr, i) !=
                    System.Runtime.InteropServices.Marshal.ReadByte(rightPtr, i))
                    return false;
            }

            return true;
        }
        finally
        {
            if (leftPtr != IntPtr.Zero)
                System.Runtime.InteropServices.Marshal.ZeroFreeBSTR(leftPtr);

            if (rightPtr != IntPtr.Zero)
                System.Runtime.InteropServices.Marshal.ZeroFreeBSTR(rightPtr);
        }
    }

    /// <summary>
    ///     Determines if a <see cref="UserCredential" /> is equal to another <see cref="UserCredential" />
    ///     .
    /// </summary>
    /// <param name="left">A <see cref="UserCredential" /> to be compared.</param>
    /// <param name="right">The other <see cref="UserCredential" /> to be compared.</param>
    /// <returns>
    ///     True if both <see cref="UserCredential" /> objects are equal to each other, false
    ///     otherwise.
    /// </returns>
    public static bool operator ==(UserCredential? left, UserCredential? right)
    {
        return Equals(left, right);
    }

    /// <summary>
    ///     Determines if a <see cref="UserCredential" /> is not equal to another
    ///     <see cref="UserCredential" />.
    /// </summary>
    /// <param name="left">A <see cref="UserCredential" /> to be compared.</param>
    /// <param name="right">The other <see cref="UserCredential" /> to be compared.</param>
    /// <returns>
    ///     True if both <see cref="UserCredential" /> objects are not equal to each other; false
    ///     otherwise.
    /// </returns>
    public static bool operator !=(UserCredential? left, UserCredential? right)
    {
        return !Equals(left, right);
    }
}