using System;
using System.Security.Cryptography;

namespace CapFrameX.Contracts.Configuration
{
    public static class AccessToken
    {
        public static string New()
            => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
