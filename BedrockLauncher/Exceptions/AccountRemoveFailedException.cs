using System;

namespace BedrockLauncher.Exceptions
{
    public class AccountRemoveFailedException : PackageManagerException
    {
        public AccountRemoveFailedException(string message, Exception innerException) : base(message, innerException) { }
        public AccountRemoveFailedException(Exception innerException) : base(innerException.Message, innerException) { }

    };
}
