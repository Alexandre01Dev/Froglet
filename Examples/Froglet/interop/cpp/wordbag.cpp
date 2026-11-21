// A small C++ library — std::string, std::vector, a class that throws — and the `extern "C"` shim that lets any
// language with a C FFI use it. The shim is the whole contract: plain C types, an opaque handle created and
// destroyed by the library, strings the library allocates released by the library, and no C++ exception ever
// leaving a shim function, since unwinding through Froglet's frames (or any C caller's) is undefined behaviour.
//
//   clang++ -std=c++17 -O2 -shared -fPIC wordbag.cpp -o libwordbag.dylib     (macOS; .so on Linux)

#include <algorithm>
#include <cstdint>
#include <cstdlib>
#include <cstring>
#include <new>
#include <sstream>
#include <stdexcept>
#include <string>
#include <vector>

#if defined(_WIN32)
#define WORDBAG_EXPORT extern "C" __declspec(dllexport)
#else
#define WORDBAG_EXPORT extern "C" __attribute__((visibility("default")))
#endif

namespace wordbag {

// The C++ side, written as C++ is: it knows nothing about the shim, and reports misuse by throwing.
class Bag {
public:
    std::size_t add(const std::string &text) {
        std::istringstream words(text);
        std::string word;
        std::size_t added = 0;
        while (words >> word) {
            if (word.size() > 32)
                throw std::length_error("a word longer than 32 bytes: " + word.substr(0, 8) + "...");
            words_.push_back(word);
            added++;
        }
        return added;
    }

    const std::string &at(std::size_t index) const { return words_.at(index); }

    std::size_t size() const { return words_.size(); }

    void sort() { std::sort(words_.begin(), words_.end()); }

    std::string join(const std::string &separator) const {
        std::string joined;
        for (std::size_t index = 0; index < words_.size(); index++) {
            if (index > 0)
                joined += separator;
            joined += words_[index];
        }
        return joined;
    }

private:
    std::vector<std::string> words_;
};

}  // namespace wordbag

namespace {

// What the shim hands out: the C++ object and the last failure's message, so the caller can ask what went wrong.
struct Handle {
    wordbag::Bag bag;
    std::string error;
};

Handle *handle_of(void *pointer) { return static_cast<Handle *>(pointer); }

// A copy the caller owns and gives back to wordbag_free_string: malloc'd, so it outlives every C++ object.
char *owned_copy(const std::string &text) {
    char *copy = static_cast<char *>(std::malloc(text.size() + 1));
    if (copy != nullptr)
        std::memcpy(copy, text.c_str(), text.size() + 1);
    return copy;
}

}  // namespace

WORDBAG_EXPORT void *wordbag_create(void) {
    return new (std::nothrow) Handle();
}

WORDBAG_EXPORT void wordbag_destroy(void *bag) {
    delete handle_of(bag);
}

// The number of words added, or -1 with the reason in wordbag_last_error. Every C++ exception stops here.
WORDBAG_EXPORT int32_t wordbag_add(void *bag, const char *text) {
    Handle *handle = handle_of(bag);
    try {
        handle->error.clear();
        return static_cast<int32_t>(handle->bag.add(text));
    } catch (const std::exception &failure) {
        handle->error = failure.what();
        return -1;
    } catch (...) {
        handle->error = "an unknown C++ exception";
        return -1;
    }
}

WORDBAG_EXPORT int64_t wordbag_count(void *bag) {
    return static_cast<int64_t>(handle_of(bag)->bag.size());
}

WORDBAG_EXPORT void wordbag_sort(void *bag) {
    handle_of(bag)->bag.sort();
}

// The word at `index`, owned by the caller, or NULL — std::vector::at throws std::out_of_range, which is caught.
WORDBAG_EXPORT char *wordbag_word(void *bag, int64_t index) {
    Handle *handle = handle_of(bag);
    try {
        if (index < 0)
            throw std::out_of_range("a negative index");
        return owned_copy(handle->bag.at(static_cast<std::size_t>(index)));
    } catch (const std::out_of_range &) {
        handle->error = "index " + std::to_string(index) + " is outside " + std::to_string(handle->bag.size()) +
            " words";
        return nullptr;
    } catch (...) {
        handle->error = "an unknown C++ exception";
        return nullptr;
    }
}

WORDBAG_EXPORT char *wordbag_join(void *bag, const char *separator) {
    Handle *handle = handle_of(bag);
    try {
        return owned_copy(handle->bag.join(separator));
    } catch (...) {
        handle->error = "the joined text could not be built";
        return nullptr;
    }
}

// Borrowed: valid until the next call on this bag. NULL when the last call succeeded.
WORDBAG_EXPORT const char *wordbag_last_error(void *bag) {
    Handle *handle = handle_of(bag);
    return handle->error.empty() ? nullptr : handle->error.c_str();
}

WORDBAG_EXPORT void wordbag_free_string(void *text) {
    std::free(text);
}
