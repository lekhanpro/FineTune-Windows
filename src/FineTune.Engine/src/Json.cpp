// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "Json.h"

#include <cmath>
#include <cstdio>
#include <cstdlib>

#include "Common.h"

namespace ft {

namespace {

const JsonValue& nullValue() {
    static const JsonValue v;
    return v;
}

void appendEscaped(std::string& out, const std::wstring& ws) {
    const std::string s = toUtf8(ws);
    out.push_back('"');
    for (unsigned char c : s) {
        switch (c) {
            case '"': out += "\\\""; break;
            case '\\': out += "\\\\"; break;
            case '\b': out += "\\b"; break;
            case '\f': out += "\\f"; break;
            case '\n': out += "\\n"; break;
            case '\r': out += "\\r"; break;
            case '\t': out += "\\t"; break;
            default:
                if (c < 0x20) {
                    char buf[8];
                    std::snprintf(buf, sizeof(buf), "\\u%04x", static_cast<unsigned>(c));
                    out += buf;
                } else {
                    out.push_back(static_cast<char>(c));
                }
        }
    }
    out.push_back('"');
}

void appendCodePoint(std::string& out, unsigned cp) {
    if (cp < 0x80) {
        out.push_back(static_cast<char>(cp));
    } else if (cp < 0x800) {
        out.push_back(static_cast<char>(0xC0 | (cp >> 6)));
        out.push_back(static_cast<char>(0x80 | (cp & 0x3F)));
    } else if (cp < 0x10000) {
        out.push_back(static_cast<char>(0xE0 | (cp >> 12)));
        out.push_back(static_cast<char>(0x80 | ((cp >> 6) & 0x3F)));
        out.push_back(static_cast<char>(0x80 | (cp & 0x3F)));
    } else {
        out.push_back(static_cast<char>(0xF0 | (cp >> 18)));
        out.push_back(static_cast<char>(0x80 | ((cp >> 12) & 0x3F)));
        out.push_back(static_cast<char>(0x80 | ((cp >> 6) & 0x3F)));
        out.push_back(static_cast<char>(0x80 | (cp & 0x3F)));
    }
}

class Parser {
public:
    explicit Parser(const std::string& text) : s_(text), i_(0) {}

    bool parseDocument(JsonValue& out) {
        skipWs();
        if (!parseValue(out, 0)) return false;
        skipWs();
        return i_ == s_.size();
    }

private:
    static constexpr int kMaxDepth = 64;

    void skipWs() {
        while (i_ < s_.size() && (s_[i_] == ' ' || s_[i_] == '\t' || s_[i_] == '\n' || s_[i_] == '\r')) ++i_;
    }
    bool literal(const char* lit) {
        size_t n = 0;
        while (lit[n] != '\0') ++n;
        if (s_.compare(i_, n, lit) != 0) return false;
        i_ += n;
        return true;
    }
    bool hex4(unsigned& v) {
        if (i_ + 4 > s_.size()) return false;
        v = 0;
        for (int k = 0; k < 4; ++k) {
            const char c = s_[i_++];
            v <<= 4;
            if (c >= '0' && c <= '9') v |= static_cast<unsigned>(c - '0');
            else if (c >= 'a' && c <= 'f') v |= static_cast<unsigned>(c - 'a' + 10);
            else if (c >= 'A' && c <= 'F') v |= static_cast<unsigned>(c - 'A' + 10);
            else return false;
        }
        return true;
    }
    bool parseString(std::wstring& out) {
        if (i_ >= s_.size() || s_[i_] != '"') return false;
        ++i_;
        std::string utf8;
        while (i_ < s_.size()) {
            const char c = s_[i_++];
            if (c == '"') {
                out = fromUtf8(utf8);
                return true;
            }
            if (static_cast<unsigned char>(c) < 0x20) return false;
            if (c != '\\') {
                utf8.push_back(c);
                continue;
            }
            if (i_ >= s_.size()) return false;
            const char e = s_[i_++];
            switch (e) {
                case '"': utf8.push_back('"'); break;
                case '\\': utf8.push_back('\\'); break;
                case '/': utf8.push_back('/'); break;
                case 'b': utf8.push_back('\b'); break;
                case 'f': utf8.push_back('\f'); break;
                case 'n': utf8.push_back('\n'); break;
                case 'r': utf8.push_back('\r'); break;
                case 't': utf8.push_back('\t'); break;
                case 'u': {
                    unsigned cp = 0;
                    if (!hex4(cp)) return false;
                    if (cp >= 0xD800 && cp <= 0xDBFF) {
                        unsigned lo = 0;
                        if (i_ + 2 > s_.size() || s_[i_] != '\\' || s_[i_ + 1] != 'u') return false;
                        i_ += 2;
                        if (!hex4(lo) || lo < 0xDC00 || lo > 0xDFFF) return false;
                        cp = 0x10000 + ((cp - 0xD800) << 10) + (lo - 0xDC00);
                    }
                    appendCodePoint(utf8, cp);
                    break;
                }
                default: return false;
            }
        }
        return false;
    }
    bool parseNumber(JsonValue& out) {
        const size_t start = i_;
        if (i_ < s_.size() && s_[i_] == '-') ++i_;
        while (i_ < s_.size() && ((s_[i_] >= '0' && s_[i_] <= '9') || s_[i_] == '.' || s_[i_] == 'e' ||
                                  s_[i_] == 'E' || s_[i_] == '+' || s_[i_] == '-')) {
            ++i_;
        }
        if (i_ == start) return false;
        const std::string token = s_.substr(start, i_ - start);
        char* end = nullptr;
        const double d = std::strtod(token.c_str(), &end);
        if (end == nullptr || *end != '\0' || !std::isfinite(d)) return false;
        out = JsonValue::makeNumber(d);
        return true;
    }
    bool parseValue(JsonValue& out, int depth) {
        if (depth > kMaxDepth || i_ >= s_.size()) return false;
        const char c = s_[i_];
        if (c == '{') {
            ++i_;
            out = JsonValue::makeObject();
            skipWs();
            if (i_ < s_.size() && s_[i_] == '}') {
                ++i_;
                return true;
            }
            for (;;) {
                skipWs();
                std::wstring key;
                if (!parseString(key)) return false;
                skipWs();
                if (i_ >= s_.size() || s_[i_] != ':') return false;
                ++i_;
                skipWs();
                JsonValue v;
                if (!parseValue(v, depth + 1)) return false;
                out.set(key, std::move(v));
                skipWs();
                if (i_ < s_.size() && s_[i_] == ',') {
                    ++i_;
                    continue;
                }
                if (i_ < s_.size() && s_[i_] == '}') {
                    ++i_;
                    return true;
                }
                return false;
            }
        }
        if (c == '[') {
            ++i_;
            out = JsonValue::makeArray();
            skipWs();
            if (i_ < s_.size() && s_[i_] == ']') {
                ++i_;
                return true;
            }
            for (;;) {
                skipWs();
                JsonValue v;
                if (!parseValue(v, depth + 1)) return false;
                out.push(std::move(v));
                skipWs();
                if (i_ < s_.size() && s_[i_] == ',') {
                    ++i_;
                    continue;
                }
                if (i_ < s_.size() && s_[i_] == ']') {
                    ++i_;
                    return true;
                }
                return false;
            }
        }
        if (c == '"') {
            std::wstring str;
            if (!parseString(str)) return false;
            out = JsonValue::makeString(str);
            return true;
        }
        if (literal("true")) {
            out = JsonValue::makeBool(true);
            return true;
        }
        if (literal("false")) {
            out = JsonValue::makeBool(false);
            return true;
        }
        if (literal("null")) {
            out = JsonValue();
            return true;
        }
        return parseNumber(out);
    }

    const std::string& s_;
    size_t i_;
};

}  // namespace

JsonValue JsonValue::makeBool(bool b) {
    JsonValue v;
    v.type_ = Type::Bool;
    v.bool_ = b;
    return v;
}
JsonValue JsonValue::makeNumber(double d) {
    JsonValue v;
    v.type_ = Type::Number;
    v.number_ = std::isfinite(d) ? d : 0.0;
    return v;
}
JsonValue JsonValue::makeString(const std::wstring& s) {
    JsonValue v;
    v.type_ = Type::String;
    v.string_ = s;
    return v;
}
JsonValue JsonValue::makeArray() {
    JsonValue v;
    v.type_ = Type::Array;
    return v;
}
JsonValue JsonValue::makeObject() {
    JsonValue v;
    v.type_ = Type::Object;
    return v;
}

const JsonValue& JsonValue::at(size_t i) const {
    if (type_ != Type::Array || i >= array_.size()) return nullValue();
    return array_[i];
}

void JsonValue::push(JsonValue v) {
    if (type_ != Type::Array) {
        *this = makeArray();
    }
    array_.push_back(std::move(v));
}

const JsonValue& JsonValue::get(const std::wstring& key) const {
    if (type_ != Type::Object) return nullValue();
    for (const auto& m : object_) {
        if (m.first == key) return m.second;
    }
    return nullValue();
}

bool JsonValue::has(const std::wstring& key) const {
    if (type_ != Type::Object) return false;
    for (const auto& m : object_) {
        if (m.first == key) return true;
    }
    return false;
}

void JsonValue::set(const std::wstring& key, JsonValue v) {
    if (type_ != Type::Object) *this = makeObject();
    for (auto& m : object_) {
        if (m.first == key) {
            m.second = std::move(v);
            return;
        }
    }
    object_.emplace_back(key, std::move(v));
}

std::string JsonValue::serialize(bool pretty) const {
    std::string out;
    serializeTo(out, pretty, 0);
    if (pretty) out.push_back('\n');
    return out;
}

void JsonValue::serializeTo(std::string& out, bool pretty, int indent) const {
    auto newline = [&](int level) {
        if (!pretty) return;
        out.push_back('\n');
        out.append(static_cast<size_t>(level) * 2, ' ');
    };
    switch (type_) {
        case Type::Null: out += "null"; break;
        case Type::Bool: out += bool_ ? "true" : "false"; break;
        case Type::Number: {
            char buf[64];
            if (std::fabs(number_) < 9.0e15 && number_ == std::floor(number_)) {
                std::snprintf(buf, sizeof(buf), "%.0f", number_);
            } else {
                std::snprintf(buf, sizeof(buf), "%.17g", number_);
            }
            out += buf;
            break;
        }
        case Type::String: appendEscaped(out, string_); break;
        case Type::Array: {
            out.push_back('[');
            for (size_t i = 0; i < array_.size(); ++i) {
                if (i > 0) out.push_back(',');
                newline(indent + 1);
                array_[i].serializeTo(out, pretty, indent + 1);
            }
            if (!array_.empty()) newline(indent);
            out.push_back(']');
            break;
        }
        case Type::Object: {
            out.push_back('{');
            for (size_t i = 0; i < object_.size(); ++i) {
                if (i > 0) out.push_back(',');
                newline(indent + 1);
                appendEscaped(out, object_[i].first);
                out += pretty ? ": " : ":";
                object_[i].second.serializeTo(out, pretty, indent + 1);
            }
            if (!object_.empty()) newline(indent);
            out.push_back('}');
            break;
        }
    }
}

bool JsonValue::parse(const std::string& text, JsonValue& out) {
    std::string body = text;
    if (body.size() >= 3 && static_cast<unsigned char>(body[0]) == 0xEF &&
        static_cast<unsigned char>(body[1]) == 0xBB && static_cast<unsigned char>(body[2]) == 0xBF) {
        body.erase(0, 3);
    }
    Parser p(body);
    JsonValue v;
    if (!p.parseDocument(v)) {
        out = JsonValue();
        return false;
    }
    out = std::move(v);
    return true;
}

}  // namespace ft
