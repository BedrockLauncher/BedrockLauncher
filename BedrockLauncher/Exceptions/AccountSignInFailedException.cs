using System;

namespace BedrockLauncher.Exceptions
{
    public class AccountSignInFailedException : PackageManagerException
    {
        public AccountSignInFailedException(string message, Exception innerException) : base(message, innerException) { }
        public AccountSignInFailedException(Exception innerException) : base(innerException.Message, innerException) { }

    };
}
