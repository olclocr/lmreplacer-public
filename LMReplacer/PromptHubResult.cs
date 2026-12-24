using System;
using System.Net;

namespace LMReplacer
{
    public enum PromptHubFailureKind
    {
        None = 0,
        Disabled = 1,
        InvalidRequest = 2,
        Transport = 3,
        HttpStatus = 4,
        InvalidPayload = 5,
        Unexpected = 6
    }

    public class PromptHubResult
    {
        internal PromptHubResult(
            PromptHubFailureKind failureKind,
            string message,
            HttpStatusCode? statusCode,
            Exception exception)
        {
            FailureKind = failureKind;
            Message = message ?? string.Empty;
            StatusCode = statusCode;
            Exception = exception;
        }

        public bool Success => FailureKind == PromptHubFailureKind.None;
        public PromptHubFailureKind FailureKind { get; }
        public string Message { get; }
        public HttpStatusCode? StatusCode { get; }
        public Exception Exception { get; }

        public string ToDiagnosticString()
        {
            string detail = string.IsNullOrWhiteSpace(Message)
                ? FailureKind.ToString()
                : Message;
            string prefix = FailureKind.ToString();

            if (StatusCode.HasValue)
            {
                prefix += string.Format(
                    " HTTP {0} ({1})",
                    (int)StatusCode.Value,
                    StatusCode.Value);
            }

            return string.Format("{0}: {1}", prefix, detail);
        }
    }

    public sealed class PromptHubResult<T> : PromptHubResult
    {
        internal PromptHubResult(
            PromptHubFailureKind failureKind,
            string message,
            HttpStatusCode? statusCode,
            Exception exception,
            T value)
            : base(failureKind, message, statusCode, exception)
        {
            Value = value;
        }

        public T Value { get; }
    }

    internal static class PromptHubResults
    {
        public static PromptHubResult Success()
        {
            return new PromptHubResult(
                PromptHubFailureKind.None,
                string.Empty,
                null,
                null);
        }

        public static PromptHubResult<T> Success<T>(T value)
        {
            return new PromptHubResult<T>(
                PromptHubFailureKind.None,
                string.Empty,
                null,
                null,
                value);
        }

        public static PromptHubResult Failure(
            PromptHubFailureKind failureKind,
            string message,
            HttpStatusCode? statusCode = null,
            Exception exception = null)
        {
            return new PromptHubResult(
                failureKind,
                message,
                statusCode,
                exception);
        }

        public static PromptHubResult<T> Failure<T>(
            PromptHubFailureKind failureKind,
            string message,
            HttpStatusCode? statusCode = null,
            Exception exception = null)
        {
            return new PromptHubResult<T>(
                failureKind,
                message,
                statusCode,
                exception,
                default(T));
        }

        public static PromptHubResult<T> CopyFailure<T>(PromptHubResult result)
        {
            if (result == null || result.Success)
            {
                throw new ArgumentException(
                    "A failed Prompt Hub result is required.",
                    nameof(result));
            }

            return Failure<T>(
                result.FailureKind,
                result.Message,
                result.StatusCode,
                result.Exception);
        }

        public static PromptHubResult CopyFailure(PromptHubResult result)
        {
            if (result == null || result.Success)
            {
                throw new ArgumentException(
                    "A failed Prompt Hub result is required.",
                    nameof(result));
            }

            return Failure(
                result.FailureKind,
                result.Message,
                result.StatusCode,
                result.Exception);
        }
    }
}
