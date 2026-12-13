using System;

namespace Hyperway.Input
{
    // Json.NET accepts JavaScript extensions. Check strict JSON without copying string values.
    internal sealed class JsonSyntax
    {
        private readonly string _text;
        private int _offset;
        private char Current => _offset < _text.Length ? _text[_offset] : '\0';

        private JsonSyntax(string text) => _text = text;

        public static void Validate(string text)
        {
            var syntax = new JsonSyntax(text);
            syntax.Value(0);
            syntax.SkipWhitespace();
            if (syntax._offset != text.Length)
                throw new FormatException("Trailing JSON content");
        }

        private void SkipWhitespace()
        {
            while (Current is ' ' or '\t' or '\r' or '\n')
                _offset++;
        }

        private bool Consume(char c)
        {
            if (Current != c)
                return false;
            _offset++;
            return true;
        }

        private void Require(char c)
        {
            if (!Consume(c))
                throw new FormatException("Invalid JSON structure");
        }

        private void Value(int depth)
        {
            if (depth > 16)
                throw new FormatException("JSON depth");
            SkipWhitespace();
            switch (Current)
            {
                case '{':
                case '[':
                    bool properties = Current == '{';
                    char end = properties ? '}' : ']';
                    _offset++;
                    SkipWhitespace();
                    if (Consume(end))
                        return;
                    do
                    {
                        if (properties)
                        {
                            SkipWhitespace();
                            ReadString();
                            SkipWhitespace();
                            Require(':');
                        }
                        Value(depth + 1);
                        SkipWhitespace();
                    } while (Consume(','));
                    Require(end);
                    break;
                case '"':
                    ReadString();
                    break;
                case 't':
                    Literal("true");
                    break;
                case 'f':
                    Literal("false");
                    break;
                case 'n':
                    Literal("null");
                    break;
                default:
                    ReadNumber();
                    break;
            }
        }

        private void Literal(string value)
        {
            foreach (char c in value)
                Require(c);
        }

        private void ReadString()
        {
            Require('"');
            while (_offset < _text.Length)
            {
                char c = _text[_offset++];
                if (c == '"')
                    return;
                if (c < ' ')
                    throw new FormatException("JSON string control character");
                if (c != '\\')
                    continue;
                if (_offset == _text.Length)
                    break;
                char escape = _text[_offset++];
                if (escape == 'u')
                {
                    for (int i = 0; i < 4; i++)
                    {
                        char hex = Current;
                        if (
                            !Digit(hex)
                            && !(hex >= 'A' && hex <= 'F')
                            && !(hex >= 'a' && hex <= 'f')
                        )
                            throw new FormatException("Invalid JSON unicode escape");
                        _offset++;
                    }
                }
                else if ("\"\\/bfnrt".IndexOf(escape) < 0)
                    throw new FormatException("Invalid JSON escape");
            }
            throw new FormatException("Unterminated JSON string");
        }

        private static bool Digit(char c) => c >= '0' && c <= '9';

        private void Digits()
        {
            if (!Digit(Current))
                throw new FormatException("Expected JSON digit");
            do _offset++;
            while (Digit(Current));
        }

        private void ReadNumber()
        {
            Consume('-');
            if (!Consume('0'))
                Digits();
            if (Consume('.'))
                Digits();
            if (Consume('e') || Consume('E'))
            {
                if (!Consume('+'))
                    Consume('-');
                Digits();
            }
        }
    }
}
