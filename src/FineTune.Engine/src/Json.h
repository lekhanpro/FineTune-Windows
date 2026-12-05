// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Tiny JSON DOM (RFC 8259 subset sufficient for the CrashGuard journal): null, bool,
// number (double), string (UTF-8 in, UTF-16 out), array, object (insertion ordered).
#pragma once
#include <map>
#include <memory>
#include <string>
#include <utility>
#include <vector>

namespace ft {

class JsonValue {
public:
    enum class Type { Null, Bool, Number, String, Array, Object };

    JsonValue() : type_(Type::Null) {}
    static JsonValue makeBool(bool b);
    static JsonValue makeNumber(double d);
    static JsonValue makeString(const std::wstring& s);
    static JsonValue makeArray();
    static JsonValue makeObject();

    Type type() const { return type_; }
    bool isNull() const { return type_ == Type::Null; }
    bool isObject() const { return type_ == Type::Object; }
    bool isArray() const { return type_ == Type::Array; }

    bool asBool(bool fallback = false) const { return type_ == Type::Bool ? bool_ : fallback; }
    double asNumber(double fallback = 0.0) const { return type_ == Type::Number ? number_ : fallback; }
    std::wstring asString(const std::wstring& fallback = std::wstring()) const {
        return type_ == Type::String ? string_ : fallback;
    }

    // Arrays
    size_t size() const { return type_ == Type::Array ? array_.size() : (type_ == Type::Object ? object_.size() : 0); }
    const JsonValue& at(size_t i) const;
    void push(JsonValue v);

    // Objects
    const JsonValue& get(const std::wstring& key) const;  // Null value when missing
    bool has(const std::wstring& key) const;
    void set(const std::wstring& key, JsonValue v);
    const std::vector<std::pair<std::wstring, JsonValue>>& members() const { return object_; }

    /// Serialize as UTF-8 JSON (compact, or 2-space indented when `pretty`).
    std::string serialize(bool pretty = false) const;
    /// Parse UTF-8 JSON. Returns false on any syntax error (out is left Null).
    static bool parse(const std::string& text, JsonValue& out);

private:
    void serializeTo(std::string& out, bool pretty, int indent) const;

    Type type_;
    bool bool_ = false;
    double number_ = 0.0;
    std::wstring string_;
    std::vector<JsonValue> array_;
    std::vector<std::pair<std::wstring, JsonValue>> object_;
};

}  // namespace ft
