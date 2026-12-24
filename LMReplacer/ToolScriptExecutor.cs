using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Jint;
using Jint.Runtime;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    internal enum ToolScriptFailureKind
    {
        None = 0,
        Canceled = 1,
        TimedOut = 2,
        StatementLimitExceeded = 3,
        RecursionLimitExceeded = 4,
        ScriptError = 5,
        InvalidDefinition = 6,
        InvalidArguments = 7
    }

    internal sealed class ToolScriptExecutionResult
    {
        private ToolScriptExecutionResult(
            bool succeeded,
            string output,
            ToolScriptFailureKind failureKind,
            string errorMessage)
        {
            Succeeded = succeeded;
            Output = output ?? string.Empty;
            FailureKind = failureKind;
            ErrorMessage = errorMessage ?? string.Empty;
        }

        public bool Succeeded { get; }
        public string Output { get; }
        public ToolScriptFailureKind FailureKind { get; }
        public string ErrorMessage { get; }

        public static ToolScriptExecutionResult Success(string output)
        {
            return new ToolScriptExecutionResult(
                true,
                output,
                ToolScriptFailureKind.None,
                string.Empty);
        }

        public static ToolScriptExecutionResult Failure(
            ToolScriptFailureKind failureKind,
            string errorMessage)
        {
            return new ToolScriptExecutionResult(
                false,
                string.Empty,
                failureKind,
                errorMessage);
        }

        public string GetToolOutput(CancellationToken cancellationToken)
        {
            if (FailureKind == ToolScriptFailureKind.Canceled)
            {
                throw new OperationCanceledException(
                    "Tool script execution was canceled.",
                    cancellationToken);
            }

            if (Succeeded)
            {
                return Output;
            }

            if (FailureKind == ToolScriptFailureKind.InvalidDefinition)
            {
                return "[Error] Invalid tool definition: " + ErrorMessage;
            }

            if (FailureKind == ToolScriptFailureKind.InvalidArguments)
            {
                return "[Error] Invalid tool arguments: " + ErrorMessage;
            }

            return "[Error] Script execution failed: " + ErrorMessage;
        }
    }

    internal sealed class ToolScriptExecutor
    {
        internal const string CalculatorToolName = "calculate_expression";
        internal const string WorkspaceFileToolName = "workspace_file";
        internal const int MaxStatements = 1000000;
        internal const int MaxRecursionDepth = 64;
        internal static readonly TimeSpan ExecutionTimeout = TimeSpan.FromSeconds(2);
        private readonly TimeSpan _executionTimeout;
        private readonly int _maxStatements;
        private readonly int _maxRecursionDepth;

        public ToolScriptExecutor()
            : this(ExecutionTimeout, MaxStatements, MaxRecursionDepth)
        {
        }

        internal ToolScriptExecutor(
            TimeSpan executionTimeout,
            int maxStatements,
            int maxRecursionDepth)
        {
            if (executionTimeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(executionTimeout));
            }

            if (maxStatements <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxStatements));
            }

            if (maxRecursionDepth <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxRecursionDepth));
            }

            _executionTimeout = executionTimeout;
            _maxStatements = maxStatements;
            _maxRecursionDepth = maxRecursionDepth;
        }

        public Task<ToolScriptExecutionResult> ExecuteAsync(
            ToolItem tool,
            string argumentsJson,
            CancellationToken cancellationToken)
        {
            if (tool == null)
            {
                throw new ArgumentNullException(nameof(tool));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromResult(
                    ToolScriptExecutionResult.Failure(
                        ToolScriptFailureKind.Canceled,
                        "Tool script execution was canceled."));
            }

            return Task.Run(
                () => ExecuteCore(tool, argumentsJson, cancellationToken),
                CancellationToken.None);
        }

        private ToolScriptExecutionResult ExecuteCore(
            ToolItem tool,
            string argumentsJson,
            CancellationToken cancellationToken)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                ToolDefinitionValidationResult definition =
                    ToolDefinitionValidator.ValidateDefinition(tool);
                if (!definition.IsValid)
                {
                    return ToolScriptExecutionResult.Failure(
                        ToolScriptFailureKind.InvalidDefinition,
                        definition.ErrorMessage);
                }

                ToolArgumentValidationResult arguments =
                    ToolDefinitionValidator.ValidateArguments(
                        tool,
                        argumentsJson);
                if (!arguments.IsValid)
                {
                    return ToolScriptExecutionResult.Failure(
                        ToolScriptFailureKind.InvalidArguments,
                        arguments.ErrorMessage);
                }

                if (string.Equals(
                    tool.Name,
                    CalculatorToolName,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return ExecuteCalculator(argumentsJson);
                }

                if (string.Equals(
                    tool.Name,
                    WorkspaceFileToolName,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return ToolScriptExecutionResult.Success(
                        WorkspaceFileIoService.Execute(
                            string.IsNullOrWhiteSpace(argumentsJson)
                                ? "{}"
                                : argumentsJson));
                }

                var engine = new Engine(options => options
                    .TimeoutInterval(_executionTimeout)
                    .MaxStatements(_maxStatements)
                    .LimitRecursion(_maxRecursionDepth)
                    .CancellationToken(cancellationToken));
                engine.SetValue(
                    "ArgsJson",
                    string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson);

                string output = engine.Evaluate(tool.ScriptBody ?? string.Empty).ToString();
                cancellationToken.ThrowIfCancellationRequested();
                return ToolScriptExecutionResult.Success(output);
            }
            catch (OperationCanceledException)
            {
                return ToolScriptExecutionResult.Failure(
                    ToolScriptFailureKind.Canceled,
                    "Tool script execution was canceled.");
            }
            catch (ExecutionCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return ToolScriptExecutionResult.Failure(
                    ToolScriptFailureKind.Canceled,
                    "Tool script execution was canceled.");
            }
            catch (TimeoutException)
            {
                return ToolScriptExecutionResult.Failure(
                    ToolScriptFailureKind.TimedOut,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Execution exceeded the {0:0.###}-second time limit.",
                        _executionTimeout.TotalSeconds));
            }
            catch (StatementsCountOverflowException)
            {
                return ToolScriptExecutionResult.Failure(
                    ToolScriptFailureKind.StatementLimitExceeded,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Execution exceeded the {0} statement limit.",
                        _maxStatements));
            }
            catch (RecursionDepthOverflowException)
            {
                return ToolScriptExecutionResult.Failure(
                    ToolScriptFailureKind.RecursionLimitExceeded,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Execution exceeded the recursion depth limit of {0}.",
                        _maxRecursionDepth));
            }
            catch (Exception ex)
            {
                return ToolScriptExecutionResult.Failure(
                    ToolScriptFailureKind.ScriptError,
                    GetExceptionMessage(ex));
            }
        }

        private static ToolScriptExecutionResult ExecuteCalculator(string argumentsJson)
        {
            JObject arguments = JObject.Parse(
                string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson);
            JToken expressionToken = arguments["expression"];
            if (expressionToken == null || expressionToken.Type != JTokenType.String)
            {
                throw new ArgumentException(
                    "Calculator argument 'expression' must be a string.");
            }

            double value = MathEvaluator.EvaluateNumber((string)expressionToken);
            return ToolScriptExecutionResult.Success(
                value.ToString("0.0", CultureInfo.InvariantCulture));
        }

        private static string GetExceptionMessage(Exception exception)
        {
            Exception current = exception;
            string message = current.Message;
            while (current.InnerException != null)
            {
                current = current.InnerException;
                if (!string.IsNullOrWhiteSpace(current.Message))
                {
                    message += " " + current.Message;
                }
            }

            return message;
        }
    }
}
