using System;
using System.Globalization;

namespace LMReplacer
{
    public static class MathEvaluator
    {
        private const int MaxExpressionLength = 4096;
        private const int MaxOperations = 512;
        private const int MaxRecursionDepth = 64;

        public static string Evaluate(string expression)
        {
            try
            {
                return EvaluateNumber(expression)
                    .ToString("0.##########", CultureInfo.InvariantCulture);
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        internal static double EvaluateNumber(string expression)
        {
            if (string.IsNullOrWhiteSpace(expression))
            {
                throw new ArgumentException("Expression is empty.", nameof(expression));
            }

            if (expression.Length > MaxExpressionLength)
            {
                throw new ArgumentException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Expression exceeds the {0}-character limit.",
                        MaxExpressionLength),
                    nameof(expression));
            }

            return new ArithmeticParser(expression).Parse();
        }

        private sealed class ArithmeticParser
        {
            private readonly string _expression;
            private int _position;
            private int _operationCount;
            private int _recursionDepth;

            public ArithmeticParser(string expression)
            {
                _expression = expression;
            }

            public double Parse()
            {
                double value = ParseAdditive();
                SkipWhitespace();
                if (_position != _expression.Length)
                {
                    throw Error("Only numbers, parentheses, and arithmetic operators are allowed.");
                }

                return EnsureFinite(value);
            }

            private double ParseAdditive()
            {
                double value = ParseMultiplicative();
                while (true)
                {
                    if (Match("+"))
                    {
                        CountOperation();
                        value = EnsureFinite(value + ParseMultiplicative());
                    }
                    else if (Match("-"))
                    {
                        CountOperation();
                        value = EnsureFinite(value - ParseMultiplicative());
                    }
                    else
                    {
                        return value;
                    }
                }
            }

            private double ParseMultiplicative()
            {
                double value = ParseUnary();
                while (true)
                {
                    if (Match("*", rejectDoubleCharacter: '*'))
                    {
                        CountOperation();
                        value = EnsureFinite(value * ParseUnary());
                    }
                    else if (Match("/"))
                    {
                        CountOperation();
                        double divisor = ParseUnary();
                        if (divisor == 0d)
                        {
                            throw Error("Division by zero is not allowed.");
                        }

                        value = EnsureFinite(value / divisor);
                    }
                    else if (Match("%"))
                    {
                        CountOperation();
                        double divisor = ParseUnary();
                        if (divisor == 0d)
                        {
                            throw Error("Division by zero is not allowed.");
                        }

                        value = EnsureFinite(value % divisor);
                    }
                    else
                    {
                        return value;
                    }
                }
            }

            private double ParseUnary()
            {
                EnterRecursion();
                try
                {
                    if (Match("+"))
                    {
                        CountOperation();
                        return ParseUnary();
                    }

                    if (Match("-"))
                    {
                        CountOperation();
                        return EnsureFinite(-ParseUnary());
                    }

                    return ParsePower();
                }
                finally
                {
                    _recursionDepth--;
                }
            }

            private double ParsePower()
            {
                double value = ParsePrimary();
                if (Match("**") || Match("^"))
                {
                    CountOperation();
                    value = EnsureFinite(Math.Pow(value, ParseUnary()));
                }

                return value;
            }

            private double ParsePrimary()
            {
                if (Match("("))
                {
                    double value = ParseAdditive();
                    if (!Match(")"))
                    {
                        throw Error("A closing parenthesis is required.");
                    }

                    return value;
                }

                return ParseNumber();
            }

            private double ParseNumber()
            {
                SkipWhitespace();
                int start = _position;
                bool hasDigits = ReadDigits();

                if (_position < _expression.Length && _expression[_position] == '.')
                {
                    _position++;
                    hasDigits = ReadDigits() || hasDigits;
                }

                if (!hasDigits)
                {
                    throw Error("A number is required.");
                }

                if (_position < _expression.Length &&
                    (_expression[_position] == 'e' || _expression[_position] == 'E'))
                {
                    _position++;
                    if (_position < _expression.Length &&
                        (_expression[_position] == '+' || _expression[_position] == '-'))
                    {
                        _position++;
                    }

                    if (!ReadDigits())
                    {
                        throw Error("The exponent is invalid.");
                    }
                }

                string token = _expression.Substring(start, _position - start);
                double value;
                if (!double.TryParse(
                    token,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out value))
                {
                    throw Error("The number is invalid.");
                }

                return EnsureFinite(value);
            }

            private bool ReadDigits()
            {
                int start = _position;
                while (_position < _expression.Length &&
                       char.IsDigit(_expression[_position]))
                {
                    _position++;
                }

                return _position > start;
            }

            private bool Match(string token, char? rejectDoubleCharacter = null)
            {
                SkipWhitespace();
                if (rejectDoubleCharacter.HasValue &&
                    _position + 1 < _expression.Length &&
                    _expression[_position] == rejectDoubleCharacter.Value &&
                    _expression[_position + 1] == rejectDoubleCharacter.Value)
                {
                    return false;
                }

                if (_position + token.Length > _expression.Length ||
                    string.CompareOrdinal(
                        _expression,
                        _position,
                        token,
                        0,
                        token.Length) != 0)
                {
                    return false;
                }

                _position += token.Length;
                return true;
            }

            private void SkipWhitespace()
            {
                while (_position < _expression.Length &&
                       char.IsWhiteSpace(_expression[_position]))
                {
                    _position++;
                }
            }

            private void CountOperation()
            {
                _operationCount++;
                if (_operationCount > MaxOperations)
                {
                    throw Error(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Expression exceeds the {0}-operation limit.",
                            MaxOperations));
                }
            }

            private void EnterRecursion()
            {
                _recursionDepth++;
                if (_recursionDepth > MaxRecursionDepth)
                {
                    throw Error(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Expression exceeds the recursion depth limit of {0}.",
                            MaxRecursionDepth));
                }
            }

            private InvalidOperationException Error(string message)
            {
                return new InvalidOperationException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} Position: {1}.",
                        message,
                        _position));
            }

            private static double EnsureFinite(double value)
            {
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    throw new InvalidOperationException(
                        "The expression result is not a finite number.");
                }

                return value;
            }
        }
    }
}
