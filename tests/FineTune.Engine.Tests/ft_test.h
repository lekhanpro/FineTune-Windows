// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0.
// Tiny self-contained, header-only test framework (no downloads needed).
//   TEST(name) { ... }               define and auto-register a test
//   CHECK(expr)                      non-fatal assertion
//   CHECK_EQ(a, b)                   non-fatal equality (values printed on failure)
//   CHECK_NEAR(a, b, tol)            non-fatal |a - b| <= tol (as double)
//   REQUIRE(expr)                    fatal assertion (aborts the current test)
//   ft_test::runAll(argc, argv)      run all tests. Arguments (any order):
//                                      [filter]          run only tests whose name contains it
//                                      --junit <file>    also write a JUnit XML report (CI)
//                                      (--junit=<file> is accepted too)
// Exit code: 0 = all run tests passed, 1 = a test failed / nothing matched / report not
// writable, 2 = bad command line.
// Values are taken by value so constexpr constants are never odr-used.
// Must stay compatible with g++ 6.3 (-std=c++1z) and MSVC C++20.
#pragma once
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <sstream>
#include <string>
#include <vector>

namespace ft_test {

typedef void (*TestFn)();

struct TestCase {
    const char* name;
    const char* file;
    TestFn fn;
};

inline std::vector<TestCase>& registry() {
    static std::vector<TestCase> tests;
    return tests;
}

struct Registrar {
    Registrar(const char* name, const char* file, TestFn fn) {
        TestCase t;
        t.name = name;
        t.file = file;
        t.fn = fn;
        registry().push_back(t);
    }
};

struct State {
    long checks;
    long failedChecks;
    bool currentFailed;
    const char* currentTest;
    std::string currentMessages;  // failure messages of the running test (JUnit report)
    State() : checks(0), failedChecks(0), currentFailed(false), currentTest("") {}
};

inline State& state() {
    static State s;
    return s;
}

struct RequireFailure {};

inline const char* baseName(const char* path) {
    const char* b = path;
    for (const char* p = path; *p; ++p) {
        if (*p == '/' || *p == '\\') b = p + 1;
    }
    return b;
}

inline void fail(const char* file, int line, const std::string& message) {
    State& s = state();
    ++s.failedChecks;
    s.currentFailed = true;
    std::printf("    FAIL %s:%d: %s\n", baseName(file), line, message.c_str());
    std::ostringstream os;
    os << baseName(file) << ":" << line << ": " << message << "\n";
    s.currentMessages += os.str();
}

inline bool check(bool ok, const char* expr, const char* file, int line) {
    ++state().checks;
    if (!ok) fail(file, line, std::string("CHECK(") + expr + ")");
    return ok;
}

template <typename A, typename B>
inline bool checkEq(A a, B b, const char* ea, const char* eb, const char* file, int line) {
    ++state().checks;
    const bool ok = (a == b);
    if (!ok) {
        std::ostringstream os;
        os << "CHECK_EQ(" << ea << ", " << eb << "): " << a << " != " << b;
        fail(file, line, os.str());
    }
    return ok;
}

inline bool checkNear(double a, double b, double tol, const char* ea, const char* eb, const char* file, int line) {
    ++state().checks;
    const bool ok = std::fabs(a - b) <= tol;  // NaN fails
    if (!ok) {
        std::ostringstream os;
        os.precision(10);
        os << "CHECK_NEAR(" << ea << ", " << eb << "): " << a << " vs " << b << " (|diff| " << std::fabs(a - b)
           << " > " << tol << ")";
        fail(file, line, os.str());
    }
    return ok;
}

struct TestResult {
    const TestCase* test;
    bool failed;
    double seconds;
    std::string messages;
};

inline std::string xmlEscape(const std::string& in) {
    std::string out;
    out.reserve(in.size());
    for (size_t i = 0; i < in.size(); ++i) {
        const unsigned char c = static_cast<unsigned char>(in[i]);
        switch (c) {
            case '&': out += "&amp;"; break;
            case '<': out += "&lt;"; break;
            case '>': out += "&gt;"; break;
            case '"': out += "&quot;"; break;
            case '\'': out += "&apos;"; break;
            default:
                // XML 1.0 forbids most control characters; keep tab / LF / CR only.
                if (c < 0x20 && c != '\t' && c != '\n' && c != '\r') {
                    out += '?';
                } else {
                    out += static_cast<char>(c);
                }
                break;
        }
    }
    return out;
}

inline std::string stripExtension(const char* file) {
    std::string name = baseName(file);
    const size_t dot = name.rfind('.');
    if (dot != std::string::npos) name.erase(dot);
    return name;
}

inline bool writeJUnit(const char* path, const std::vector<TestResult>& results, double totalSeconds) {
    std::FILE* f = std::fopen(path, "wb");
    if (f == nullptr) return false;
    int failures = 0;
    for (size_t i = 0; i < results.size(); ++i) {
        if (results[i].failed) ++failures;
    }
    const int count = static_cast<int>(results.size());
    std::fprintf(f, "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
    std::fprintf(f, "<testsuites name=\"FineTune.Engine.Tests\" tests=\"%d\" failures=\"%d\" errors=\"0\" time=\"%.3f\">\n",
                 count, failures, totalSeconds);
    std::fprintf(f,
                 "  <testsuite name=\"FineTune.Engine.Tests\" tests=\"%d\" failures=\"%d\" errors=\"0\" skipped=\"0\" "
                 "time=\"%.3f\">\n",
                 count, failures, totalSeconds);
    for (size_t i = 0; i < results.size(); ++i) {
        const TestResult& r = results[i];
        std::fprintf(f, "    <testcase classname=\"FineTune.Engine.Tests.%s\" name=\"%s\" file=\"%s\" time=\"%.6f\"",
                     xmlEscape(stripExtension(r.test->file)).c_str(), xmlEscape(r.test->name).c_str(),
                     xmlEscape(baseName(r.test->file)).c_str(), r.seconds);
        if (!r.failed) {
            std::fprintf(f, "/>\n");
            continue;
        }
        std::string firstLine = r.messages;
        const size_t nl = firstLine.find('\n');
        if (nl != std::string::npos) firstLine.erase(nl);
        if (firstLine.empty()) firstLine = "test failed";
        std::fprintf(f, ">\n      <failure message=\"%s\" type=\"assertion\">%s</failure>\n    </testcase>\n",
                     xmlEscape(firstLine).c_str(), xmlEscape(r.messages).c_str());
    }
    std::fprintf(f, "  </testsuite>\n</testsuites>\n");
    const bool writeOk = std::ferror(f) == 0;
    const bool closeOk = std::fclose(f) == 0;
    return writeOk && closeOk;
}

inline void printUsage(std::FILE* out, int argc, char** argv) {
    std::fprintf(out, "usage: %s [name-filter] [--junit <file>]\n", argc > 0 ? argv[0] : "FineTune.Engine.Tests");
}

inline int runAll(int argc, char** argv) {
    const char* filter = nullptr;
    const char* junitPath = nullptr;
    for (int i = 1; i < argc; ++i) {
        if (std::strcmp(argv[i], "--junit") == 0) {
            if (i + 1 >= argc) {
                printUsage(stderr, argc, argv);
                return 2;
            }
            junitPath = argv[++i];
        } else if (std::strncmp(argv[i], "--junit=", 8) == 0) {
            junitPath = argv[i] + 8;
        } else if (std::strcmp(argv[i], "--help") == 0 || std::strcmp(argv[i], "-h") == 0) {
            printUsage(stdout, argc, argv);
            return 0;
        } else if (argv[i][0] == '-' && argv[i][1] == '-') {
            std::fprintf(stderr, "unknown option %s\n", argv[i]);
            printUsage(stderr, argc, argv);
            return 2;
        } else {
            filter = argv[i];
        }
    }
    if (junitPath != nullptr && junitPath[0] == '\0') {
        printUsage(stderr, argc, argv);
        return 2;
    }

    typedef std::chrono::steady_clock Clock;
    const Clock::time_point suiteStart = Clock::now();
    int passed = 0, failed = 0, run = 0;
    std::vector<TestResult> results;
    std::vector<TestCase>& tests = registry();
    results.reserve(tests.size());
    for (size_t i = 0; i < tests.size(); ++i) {
        const TestCase& t = tests[i];
        if (filter != nullptr && std::strstr(t.name, filter) == nullptr) continue;
        ++run;
        State& s = state();
        s.currentFailed = false;
        s.currentTest = t.name;
        s.currentMessages.clear();
        const Clock::time_point start = Clock::now();
        try {
            t.fn();
        } catch (const RequireFailure&) {
            s.currentFailed = true;
        } catch (...) {
            fail(t.file, 0, "unexpected exception");
        }
        TestResult r;
        r.test = &t;
        r.failed = s.currentFailed;
        r.seconds = std::chrono::duration<double>(Clock::now() - start).count();
        r.messages = s.currentMessages;
        results.push_back(r);
        if (s.currentFailed) {
            ++failed;
            std::printf("[FAIL] %s (%s)\n", t.name, baseName(t.file));
        } else {
            ++passed;
            std::printf("[ OK ] %s\n", t.name);
        }
    }
    std::printf("\n%d tests run, %d passed, %d failed; %ld checks, %ld failed checks\n", run, passed, failed,
                state().checks, state().failedChecks);
    if (junitPath != nullptr) {
        const double total = std::chrono::duration<double>(Clock::now() - suiteStart).count();
        if (!writeJUnit(junitPath, results, total)) {
            std::fprintf(stderr, "error: cannot write JUnit report to %s\n", junitPath);
            return 1;
        }
        std::printf("JUnit report written to %s\n", junitPath);
    }
    if (run == 0) {
        std::printf("no tests matched\n");
        return 1;
    }
    return failed == 0 ? 0 : 1;
}

}  // namespace ft_test

#define FT_TEST_CAT2(a, b) a##b
#define FT_TEST_CAT(a, b) FT_TEST_CAT2(a, b)

#define TEST(name)                                                                       \
    static void name();                                                                  \
    static ::ft_test::Registrar FT_TEST_CAT(name, _registrar)(#name, __FILE__, &name);   \
    static void name()

#define CHECK(expr) ::ft_test::check(static_cast<bool>(expr), #expr, __FILE__, __LINE__)

#define CHECK_EQ(a, b) ::ft_test::checkEq((a), (b), #a, #b, __FILE__, __LINE__)

#define CHECK_NEAR(a, b, tol)                                                                    \
    ::ft_test::checkNear(static_cast<double>(a), static_cast<double>(b), static_cast<double>(tol), \
                         #a, #b, __FILE__, __LINE__)

#define REQUIRE(expr)                                                                     \
    do {                                                                                  \
        if (!::ft_test::check(static_cast<bool>(expr), #expr, __FILE__, __LINE__)) {      \
            throw ::ft_test::RequireFailure();                                            \
        }                                                                                 \
    } while (0)
