# Froglet by keyword

One entry per word: `grep -n -i -A 8 "^## split"` reads one. A word comes from the Keywords: line of a usage example's prompt.md (its folder is Tools/FrogletEvals/suites/froglet-usage/tasks/<id>/), or from the keyword lists of Editors/Language/froglet-language.json. Each example has solution.flet, prompt.md with its output, and driver.flet when something calls it.

## !!
- `null-require`: Turn a nullable value into a non-null one, or fail

## != null
- `null-check`: Check for null before using a value

## #if
- `std-platform-target`: Choose code for the web build or the native build

## ${}
- `text-interpolate`: Insert variables into a string (string interpolation)
- `text-interpolate-expression`: Put an expression inside a string template

## %
- `num-divmod`: Split a quantity into quotient and remainder (minutes and seconds)
- `num-even-odd`: Check whether a number is even or odd
- `num-modulo-negative`: Wrap a negative number into a range (positive modulo)
- `num-percent`: Compute a percentage with integers

## % 10
- `num-digit-sum`: Sum the digits of an integer

## %-10s
- `print-table-row`: Print aligned table rows

## %.1f
- `print-float`: Print a Float with its decimals (3.0, not 3)

## %.2f
- `num-fixed-decimals`: Show a number with a fixed number of decimals

## %03d
- `text-zero-pad-number`: Format a number with leading zeros

## &
- `set-union-intersection`: Compute the union and intersection of two sets

## (int) -> int
- `fn-function-type`: Take a function as a parameter

## **
- `num-int-power`: Raise an integer to a power
- `std-math-pow`: Raise a number to a power, for compound interest

## **b}
- `map-merge`: Merge two maps, the second one winning

## *args
- `fn-varargs`: Accept any number of arguments

## +
- `list-concat`: Concatenate two lists
- `text-concatenate`: Concatenate strings

## -
- `set-difference`: Remove from a set the values another set holds

## -1
- `list-index-of`: Find the position of a value in a list
- `null-return-none`: Return null when a function has no result
- `text-indexof`: Find the position of a substring

## ->
- `fn-lambda`: Write a lambda (anonymous function)

## .5
- `num-round-half`: Round halves (2.5, -2.5) the way you expect

## / 10
- `num-digit-sum`: Sum the digits of an integer

## //
- `num-floor-division`: Divide negative integers rounding down (floor division)

## 0 to 20
- `num-range-list`: Make a list of numbers from A to B by a step

## 0 until size
- `loop-list-indexes`: Loop over the indexes of a list

## 0.1 + 0.2
- `num-float-compare`: Compare two Floats for equality
- `num-money-cents`: Add money amounts without Float errors

## 1 to n
- `loop-sum-range`: Sum the integers from 1 to n

## 1..n
- `loop-range-exclusive`: Loop over the numbers from 1 to 5
- `num-range-inclusive`: Loop from 1 to N, N included

## 1.0
- `num-float-list`: Make a list of Floats from whole numbers

## 1e+22
- `print-large-small-float`: Print a very large or very small Float without an exponent

## 1e-05
- `print-large-small-float`: Print a very large or very small Float without an exponent

## 255
- `num-byte-overflow`: Add to a Byte (UInt8) past 255

## 2d
- `loop-nested-grid`: Loop over the rows and cells of a grid

## 2d dict
- `map-nested`: Add a value to a nested map

## 2d list
- `list-grid-create`: Create a two-dimensional grid (list of lists)
- `recipe-matrix`: Multiply two matrices stored as lists of lists

## 3.0
- `print-float`: Print a Float with its decimals (3.0, not 3)

## 64-bit
- `num-overflow`: Detect integer overflow

## ::
- `fn-method-callback`: Pass an object's method as a callback
- `fn-pass-named-function`: Pass a named function as an argument

## ::class
- `print-type`: Print the type of a value

## <float>
- `generic-explicit-type`: Give a generic function's type argument explicitly

## <t>
- `generic-function`: Write a generic function

## ==
- `class-equals-hashcode`: Compare two objects by value (equals and hashCode)
- `list-equal-contents`: Compare two lists by their contents
- `record-equality`: Compare two records by value
- `text-equals-ignore-case`: Compare two strings for equality, ignoring case

## =>
- `fn-lambda`: Write a lambda (anonymous function)

## ?
- `error-question-mark`: Pass an error up to the caller with ?

## ? operator
- `recipe-bank-account`: Model a bank account that refuses overdrafts

## ?.
- `class-nullable-field`: Declare a field that may be null
- `null-safe-chain`: Chain lookups that may each be missing
- `null-typed-safe-call`: Call a method on a value read with get

## ?.foreach
- `null-optional-loop`: Loop over a list that may be null

## ?:
- `null-default`: Use a default value when a value is null
- `text-default-if-null`: Use a default when a string is null
- `text-pluralize`: Choose singular or plural in a message

## ?: throw
- `error-throw-expression`: Fail when a value is missing

## ??
- `class-nullable-field`: Declare a field that may be null
- `null-default`: Use a default value when a value is null
- `null-typed-safe-call`: Call a method on a value read with get
- `print-null`: Print a value that may be null
- `text-default-if-null`: Use a default when a string is null

## ?? throw
- `null-require`: Turn a nullable value into a non-null one, or fail

## @override
- `class-override`: Override a method in a subclass

## @staticmethod
- `class-static-members`: Declare a static field and a static method

## [0] * n
- `list-fill-n`: Create a list holding n copies of a value

## [::-1]
- `list-reverse`: Reverse a list

## [[0]*n]*m
- `list-grid-create`: Create a two-dimensional grid (list of lists)

## []
- `list-is-empty`: Create an empty list and test whether it is empty

## \n
- `text-escapes`: Put quotes, tabs, backslashes or a dollar sign in a string
- `text-multiline`: Write a multi-line string

## \t
- `text-escapes`: Put quotes, tabs, backslashes or a dollar sign in a string

## ^
- `num-int-power`: Raise an integer to a power
- `std-math-pow`: Raise a number to a power, for compound interest

## __eq__
- `class-equals-hashcode`: Compare two objects by value (equals and hashCode)

## __hash__
- `class-equals-hashcode`: Compare two objects by value (equals and hashCode)

## __init__
- `class-constructor`: Declare a class with a constructor

## __repr__
- `class-tostring`: Control how an object prints (toString)

## __str__
- `class-tostring`: Control how an object prints (toString)
- `print-object`: Make an object print nicely (toString)

## abbreviate
- `text-truncate-ellipsis`: Shorten a string with an ellipsis

## abc
- `class-abstract`: Declare an abstract class with an abstract method

## abortcontroller
- `std-parallel-cancel`: Cancel a parallel call with a token
- `std-streams-cancel`: Stop reading a stream so its producer stops

## abs
- `num-abs`: Get the absolute value of an integer
- `std-math-abs`: Compare two Floats within a tolerance with abs

## absent
- `null-declare`: Declare a variable that may be absent

## absolute value
- `num-abs`: Get the absolute value of an integer
- `std-math-abs`: Compare two Floats within a tolerance with abs

## abstract
Language keyword (declaration, Editors/Language/froglet-language.json).
Examples that write it (text match): `class-abstract`, `iface-default-method`.

## abstract base class
- `iface-default-method`: Share a method body between implementations (no default methods)

## abstract class
- `class-abstract`: Declare an abstract class with an abstract method

## abstract method
- `class-abstract`: Declare an abstract class with an abstract method

## abstract methods
- `iface-implement`: Declare an interface and implement it in a class

## abstract property
- `iface-property`: Require a property in an interface

## access modifier
- `class-private-field`: Make a field private

## accumulate
- `list-fold`: Combine all elements into one value (fold, reduce)
- `list-sum`: Sum the numbers of a list
- `loop-accumulate`: Keep a running total across a loop
- `text-build-in-loop`: Build a string piece by piece in a loop (StringBuilder)

## acquire
- `std-sync-semaphore`: Limit how many async tasks run at once with a Semaphore

## actor
- `std-actors-call`: Ask an actor a question and wait for its answer
- `std-actors-spawn-send`: Start an actor and send it messages

## actor failure
- `std-actors-exited`: Catch the error of an actor nobody supervises

## actor name
- `std-actors-lookup`: Find a running actor by its name

## actor status
- `std-actors-status`: Check whether an actor runs and how often it restarted

## adapter
- `std-streams-from-channel`: Turn a channel into a stream

## add
- `list-create-typed`: Create a list with an element type and add to it
- `set-create-add`: Create a set and add values to it

## add at index
- `list-insert-at`: Insert an element at a position in a list

## add up
- `list-sum`: Sum the numbers of a list

## add values
- `map-merge-counts`: Merge two count maps by adding their values

## add(index, element)
- `list-insert-at`: Insert an element at a position in a list

## addall
- `list-concat`: Concatenate two lists
- `set-union-intersection`: Compute the union and intersection of two sets

## affinity
- `std-workers-affinity`: Ask for a worker to run on a performance core

## after
Listed under futureKeywords in Editors/Language/froglet-language.json.
Examples that write it (text match): `std-sync-permit-release`, `std-actors-status`.

## aggregate
- `list-fold`: Combine all elements into one value (fold, reduce)

## akka
- `std-actors-spawn-send`: Start an actor and send it messages

## akka actorselection
- `std-actors-lookup`: Find a running actor by its name

## akka ask
- `std-actors-call`: Ask an actor a question and wait for its answer

## algebraic data type
- `enum-payload`: Give enum cases values (payloads)
- `enum-recursive`: Build a recursive data type (an expression tree)

## aliasing
- `class-copy-object`: Copy an object instead of sharing it
- `list-copy`: Copy a list instead of sharing it

## align
- `print-table-row`: Print aligned table rows

## align right
- `text-pad-left`: Pad a string on the left to a width (padStart)

## aligned columns
- `recipe-aligned-report`: Print a text report with aligned columns

## alive
- `std-actors-status`: Check whether an actor runs and how often it restarted

## all cases
- `enum-all-values`: List every value of an enum

## allresults
- `std-parallel-all-results`: Run tasks at once and collect each success or failure

## allsettled
- `std-parallel-all-results`: Run tasks at once and collect each success or failure
- `std-parallel-map-results`: Keep going when some elements fail, with mapResults

## almost equal
- `std-math-abs`: Compare two Floats within a tolerance with abs

## alphabetical
- `list-sort-strings-ignore-case`: Sort strings alphabetically, ignoring case
- `text-sort`: Sort a list of strings

## alphabetical order
- `text-compare-order`: Compare two strings alphabetically (compareTo)

## alternate constructor
- `class-named-constructor`: Add a second, named constructor

## always run
- `error-finally`: Run cleanup code whether or not an error happens

## andthen
- `fn-compose`: Combine two functions into one

## angle
- `std-math-tan`: Use the tangent of an angle, for the height of a tree

## angle of a vector
- `std-math-atan2`: Get the angle of a vector with atan2

## anonymous function
- `fn-lambda`: Write a lambda (anonymous function)

## answer
- `std-actors-call`: Ask an actor a question and wait for its answer

## any
- `list-contains`: Check whether a list contains a value

## append
- `list-create-typed`: Create a list with an element type and add to it
- `text-build-in-loop`: Build a string piece by piece in a loop (StringBuilder)
- `text-concatenate`: Concatenate strings

## append list
- `list-concat`: Concatenate two lists

## append while iterating
- `loop-growing-list`: Loop over a list that grows during the loop (work list)

## apply
- `list-map`: Transform every element into a new list (map)

## approximately equal
- `num-float-compare`: Compare two Floats for equality

## arange
- `num-range-list`: Make a list of numbers from A to B by a step

## arctangent
- `std-math-atan2`: Get the angle of a vector with atan2

## argmax
- `list-max-by`: Find the element with the largest field
- `map-max-value`: Find the key with the largest value

## argparse
- `recipe-command-line`: Parse a small command line of flags and options

## argument labels
- `fn-named-args`: Pass arguments by name

## argv
- `recipe-command-line`: Parse a small command line of flags and options

## arithmeticexception
- `error-runtime-errors`: Catch built-in run-time errors (index, division by zero)
- `num-division-by-zero`: Divide without crashing when the divisor is zero

## array
- `list-create-typed`: Create a list with an element type and add to it

## array of floats
- `num-float-list`: Make a list of Floats from whole numbers

## array to string
- `print-list`: Print a list, with quotes around its strings

## array(n)
- `list-fill-n`: Create a list holding n copies of a value

## array(n) { }
- `list-grid-create`: Create a two-dimensional grid (list of lists)

## arrayblockingqueue
- `std-sync-channel-capacity`: Make a sender wait while a bounded channel is full

## arraydeque
- `list-stack-pop`: Use a list as a stack (push, peek, pop)
- `recipe-queue-simulation`: Simulate customers waiting in a queue
- `set-deque-queue`: Use a first-in, first-out queue

## arraylist
- `class-list-field`: Keep a list inside an object and hand out a copy
- `list-create-typed`: Create a list with an element type and add to it

## arrayof
- `list-fill-n`: Create a list holding n copies of a value

## arrays.equals
- `list-equal-contents`: Compare two lists by their contents

## arrays.sort
- `list-sort-in-place`: Sort a list of numbers

## arrays.tostring
- `print-list`: Print a list, with quotes around its strings

## arrow function
- `fn-lambda`: Write a lambda (anonymous function)

## arrow function this
- `fn-capture-this`: Change an object's field from a lambda made in a method

## as
Language keyword (declaration, Editors/Language/froglet-language.json).
Examples that write it (text match): `num-round-half`, `num-nan`, `num-round-to-decimals` and 45 more.

## as?
- `class-type-test`: Check an object's class at run time (is, as?, match)
- `iface-type-test`: Check whether a value implements an interface
- `null-safe-cast`: Cast a value only when it has the right type

## ascending
- `list-sort-in-place`: Sort a list of numbers

## ascii
- `text-char-code`: Get a character's code and turn a code back into a character

## ask
- `std-actors-call`: Ask an actor a question and wait for its answer

## asreversed
- `list-reverse`: Reverse a list

## assign
- `map-set-update`: Replace the value of an existing key

## associate
- `map-from-two-lists`: Build a map from a list of keys and a list of values

## associateby
- `map-invert`: Invert a map (swap keys and values)

## associated values
- `enum-payload`: Give enum cases values (payloads)

## ast
- `enum-recursive`: Build a recursive data type (an expression tree)

## async
- `async-declare`: Declare an async function and get its value

## async def
- `async-declare`: Declare an async function and get its value

## async error
- `async-try-catch`: Catch the error of an async call

## async fun
- `async-declare`: Declare an async function and get its value

## async generator
- `std-streams-generate`: Produce a stream from an async function with generate and push

## async iterable
- `std-streams-collect`: Read a whole stream into a list

## async iterator
- `std-sync-channel-next`: Read a channel step by step with next() and Received

## async main
- `async-entry-point`: Start async code from the top level of a file

## asyncio.create_task
- `async-detach`: Start an async task in the background and carry on

## asyncio.gather
- `async-future-all`: Run several async calls at once and wait for all of them
- `async-pool-together`: Run two independent computations at the same time
- `std-parallel-all`: Run a few different tasks at once and get every result

## asyncio.queue
- `std-sync-channel-for-await`: Send values through a channel and read them until it closes

## asyncio.queue maxsize
- `std-sync-channel-capacity`: Make a sender wait while a bounded channel is full

## asyncio.run
- `async-entry-point`: Start async code from the top level of a file

## asyncio.semaphore
- `std-sync-semaphore`: Limit how many async tasks run at once with a Semaphore

## asyncio.sleep
- `async-sleep`: Wait for a while inside an async function

## asyncio.wait first_completed
- `async-future-any`: Use whichever async call finishes first

## asyncio.wait_for
- `async-timeout`: Give up on a slow async call after a timeout

## at
Listed under futureKeywords in Editors/Language/froglet-language.json.
Examples that write it (text match): `text-key-value`, `list-remove-value`, `list-safe-index` and 10 more.

## atan2
- `std-math-atan2`: Get the angle of a vector with atan2

## atof
- `text-parse-float`: Parse a decimal number from a string

## atoi
- `text-parse-int`: Parse an integer from a string

## attribute
- `class-field-defaults`: Give class fields default values

## autovivification
- `map-nested`: Add a value to a nested map

## available permits
- `std-sync-permit-release`: Give a permit back by hand and count free permits

## average
- `list-average`: Compute the average of a list of integers
- `num-average`: Compute the average of a list of integers
- `recipe-grade-book`: Average students' grades and assign letter grades
- `recipe-statistics`: Compute the mean, median and standard deviation of numbers

## avg
- `list-average`: Compute the average of a list of integers
- `num-average`: Compute the average of a list of integers

## await
- `async-declare`: Declare an async function and get its value
- `async-try-catch`: Catch the error of an async call
- `std-sync-channel-receive`: Receive single values from a channel

## awaitall
- `async-future-all`: Run several async calls at once and wait for all of them

## background task
- `async-detach`: Start an async task in the background and carry on

## backpressure
- `std-actors-trysend`: Offer a message to an actor without waiting
- `std-sync-channel-capacity`: Make a sender wait while a bounded channel is full

## backslash
- `text-escapes`: Put quotes, tabs, backslashes or a dollar sign in a string

## backwards
- `list-reverse`: Reverse a list
- `loop-backwards`: Count down from 5 to 1
- `text-reverse`: Reverse a string

## balance
- `recipe-bank-account`: Model a bank account that refuses overdrafts

## band
- `std-workers-bands`: Split a range of rows evenly between workers

## bands
- `std-workers-bands`: Split a range of rows evenly between workers

## bank account
- `recipe-bank-account`: Model a bank account that refuses overdrafts

## bank queue
- `recipe-queue-simulation`: Simulate customers waiting in a queue

## banker's rounding
- `num-round-half`: Round halves (2.5, -2.5) the way you expect

## base class
- `class-abstract`: Declare an abstract class with an abstract method
- `class-inheritance`: Extend a base class and call its constructor

## base class plus interface
- `iface-with-base-class`: Extend a class and implement an interface at the same time

## base method
- `class-super-method`: Call the parent's version of an overridden method

## baz
- `iface-with-base-class`: Extend a class and implement an interface at the same time

## behaviour on enum
- `enum-no-methods`: Add a method to an enum

## best element
- `list-max-by`: Find the element with the largest field

## between
- `text-between`: Extract the text between two markers

## between min and max
- `num-clamp`: Clamp a value between a minimum and a maximum

## bfs
- `loop-growing-list`: Loop over a list that grows during the loop (work list)

## bidirectional
- `map-invert`: Invert a map (swap keys and values)

## big float
- `print-large-small-float`: Print a very large or very small Float without an exponent

## big.little
- `std-workers-affinity`: Ask for a worker to run on a performance core

## bigdecimal
- `num-money-cents`: Add money amounts without Float errors

## binding
- `enum-match-variable`: Compare a payload with a variable in a match

## bisect
- `set-sorted-set`: Keep values sorted and find the nearest one

## blank
- `null-vs-empty`: Tell an absent value from an empty string

## blank check
- `text-is-blank`: Check whether a string is empty or only spaces

## blank line
- `print-empty-line`: Print an empty line

## blocking
- `std-parallel-map-blocking`: Run a parallel map from top-level code

## blocking wait
- `std-workers-join-blocking`: Wait for a worker from top-level code

## blockingqueue
- `std-sync-channel-for-await`: Send values through a channel and read them until it closes
- `std-workers-channel`: Send values from a worker thread over a WorkerChannel

## bound
- `num-clamp`: Clamp a value between a minimum and a maximum

## bound method
- `fn-method-callback`: Pass an object's method as a callback

## bound this
- `fn-capture-this`: Change an object's field from a lambda made in a method

## bounded channel
- `std-sync-channel-capacity`: Make a sender wait while a bounded channel is full

## bounded concurrency
- `std-streams-map-async`: Call an async function on each item, a few at a time

## bounded queue
- `set-deque-window`: Keep only the last n values (a sliding window)

## bounded type
- `generic-compare`: Compare values of a generic type

## bounds check
- `list-safe-index`: Read an index that may be out of range

## box
- `enum-recursive`: Build a recursive data type (an expression tree)

## box<t>
- `generic-class`: Write a generic container (no generic classes yet)

## brackets
- `text-between`: Extract the text between two markers

## break
Language keyword (control, Editors/Language/froglet-language.json).
- `loop-break`: Stop a loop at the first match

## break outer
- `loop-nested-exit`: Leave two nested loops at once

## break@outer
- `loop-nested-exit`: Leave two nested loops at once

## btreemap
- `set-sorted-map`: Keep a map sorted by key

## bucket
- `map-group-by`: Group the elements of a list by a key

## budget
Listed under futureKeywords in Editors/Language/froglet-language.json.
No verified example writes it.

## buffered channel
- `std-sync-channel-capacity`: Make a sender wait while a bounded channel is full

## buildstring
- `text-build-in-loop`: Build a string piece by piece in a loop (StringBuilder)

## burst
- `std-streams-debounce`: Keep only the last item of each burst with debounce

## by 2
- `loop-step`: Count by twos from 0 to 10

## byte
- `num-byte-overflow`: Add to a Byte (UInt8) past 255

## bytes
- `std-memory-pressure`: Drop a cache when the program is under memory pressure
- `text-length`: Get the length of a string

## cache
- `async-future-resolved`: Return a Future without an async function
- `fn-recursion`: Write a recursive function (and memoize it)

## cache eviction
- `std-memory-pressure`: Drop a cache when the program is under memory pressure

## caesar
- `text-char-code`: Get a character's code and turn a code back into a character

## call
- `std-actors-call`: Ask an actor a question and wait for its answer

## call overridden method
- `class-super-method`: Call the parent's version of an overridden method

## callback
- `async-then`: React to a Future's result with then
- `class-function-field`: Store a function in a field and call it
- `fn-capture-this`: Change an object's field from a lambda made in a method
- `fn-function-type`: Take a function as a parameter
- `fn-method-callback`: Pass an object's method as a callback
- `fn-pass-named-function`: Pass a named function as an argument
- `generic-higher-order`: Write a generic function that takes a function

## callback to future
- `async-future-from`: Wrap a callback API in a Future

## callbacks list
- `fn-list-of-functions`: Keep functions in a list and run them in order

## cancel
- `async-cancel-timer`: Cancel a pending sleep so it never completes
- `std-parallel-cancel`: Cancel a parallel call with a token
- `std-streams-cancel`: Stop reading a stream so its producer stops

## cancel timer
- `async-cancel-timer`: Cancel a pending sleep so it never completes

## cancellation token
- `std-parallel-cancel`: Cancel a parallel call with a token

## cancellationtoken
- `async-cancel-timer`: Cancel a pending sleep so it never completes
- `std-parallel-cancel`: Cancel a parallel call with a token

## cancelled
- `std-parallel-cancel`: Cancel a parallel call with a token

## canceltoken
- `std-parallel-cancel`: Cancel a parallel call with a token

## capacity
- `std-actors-trysend`: Offer a message to an actor without waiting
- `std-sync-channel-capacity`: Make a sender wait while a bounded channel is full

## capitalise
- `text-capitalize`: Capitalize the first letter of a string

## capitalize
- `text-capitalize`: Capitalize the first letter of a string

## capitalize words
- `text-title-case`: Capitalize every word of a sentence

## capture this
- `fn-capture-this`: Change an object's field from a lambda made in a method

## captured loop variable
- `fn-loop-capture`: Capture a loop variable in a lambda

## captured variable
- `fn-closure-counter`: Keep state in a closure

## case
- `text-match-string`: Switch on a string value

## case analysis
- `enum-match`: Handle every case of an enum with match

## case class
- `enum-nested-pattern`: Match a record inside an enum payload

## case conversion
- `text-upper-lower`: Convert a string to upper or lower case

## case if
- `enum-guard`: Add a condition to a match arm (no guards)

## case insensitive
- `list-sort-strings-ignore-case`: Sort strings alphabetically, ignoring case

## case-insensitive
- `text-contains-ignore-case`: Check whether a string contains another, ignoring case
- `text-equals-ignore-case`: Compare two strings for equality, ignoring case

## case-insensitive sort
- `text-sort-ignore-case`: Sort strings alphabetically, ignoring case

## case_insensitive_order
- `text-sort-ignore-case`: Sort strings alphabetically, ignoring case

## casefold
- `text-contains-ignore-case`: Check whether a string contains another, ignoring case
- `text-equals-ignore-case`: Compare two strings for equality, ignoring case

## caseiterable
- `enum-all-values`: List every value of an enum

## cases
- `enum-plain`: Declare a simple enum

## cast
- `num-int-to-float`: Store a whole number as a Float

## cast float to int
- `num-round-to-int`: Round a Float to the nearest integer

## catch
Language keyword (control, Editors/Language/froglet-language.json).
- `async-try-catch`: Catch the error of an async call

## catch and rethrow
- `error-rethrow`: Log an error and let it continue upwards

## catch block
- `error-throw-catch`: Throw an error and catch it

## catch order
- `error-typed-catch`: Catch different error types differently

## catch specific
- `error-typed-catch`: Catch different error types differently

## catch to result
- `error-throw-to-result`: Turn a thrown error into a Result

## ceil
- `num-floor-ceil`: Round down (floor) and up (ceil)
- `std-math-ceil`: Round up with ceil, for the number of pages

## ceiling
- `num-floor-ceil`: Round down (floor) and up (ceil)
- `set-sorted-set`: Keep values sorted and find the nearest one
- `std-math-ceil`: Round up with ceil, for the number of pages

## celsius
- `recipe-temperature-table`: Print a conversion table with a stepped loop

## cents
- `num-money-cents`: Add money amounts without Float errors
- `num-round-to-decimals`: Round a Float to 2 decimal places, as a number
- `recipe-bank-account`: Model a bank account that refuses overdrafts

## chain
- `fn-list-of-functions`: Keep functions in a list and run them in order
- `list-flatten`: Flatten a list of lists
- `null-safe-chain`: Chain lookups that may each be missing

## chaining
- `fn-compose`: Combine two functions into one

## change
- `std-store-change`: Migrate a store field when a reload changes its type

## change value
- `map-set-update`: Replace the value of an existing key

## channel
- `std-sync-channel-close`: Close a channel and still read what it holds
- `std-sync-channel-for-await`: Send values through a channel and read them until it closes
- `std-sync-channel-next`: Read a channel step by step with next() and Received
- `std-sync-channel-receive`: Receive single values from a channel
- `std-sync-channel-trysend`: Offer a value to a full channel without waiting

## channel between threads
- `std-workers-channel`: Send values from a worker thread over a WorkerChannel

## channel to stream
- `std-streams-from-channel`: Turn a channel into a stream

## channelclosed
- `std-sync-channel-close`: Close a channel and still read what it holds

## char code
- `text-char-code`: Get a character's code and turn a code back into a character

## character at
- `text-char-at`: Get the character at an index

## characters
- `loop-string-chars`: Loop over the characters of a string
- `text-walk-characters`: Loop over the characters of a string

## charat
- `loop-string-chars`: Loop over the characters of a string
- `text-char-at`: Get the character at an index

## charcodeat
- `text-char-code`: Get a character's code and turn a code back into a character

## chars
- `loop-string-chars`: Loop over the characters of a string

## chars()
- `text-walk-characters`: Loop over the characters of a string

## checked arithmetic
- `num-overflow`: Detect integer overflow

## checknotnull
- `null-require`: Turn a nullable value into a non-null one, or fail

## chomp
- `text-trim`: Trim whitespace from both ends

## chr
- `text-char-code`: Get a character's code and turn a code back into a character

## chunk
- `std-workers-bands`: Split a range of rows evenly between workers

## circle area
- `std-math-pi`: Use the constant pi for the area and circumference of a circle

## circular buffer
- `set-deque-window`: Keep only the last n values (a sliding window)

## circular index
- `num-modulo-negative`: Wrap a negative number into a range (positive modulo)

## circumference
- `std-math-pi`: Use the constant pi for the area and circumference of a circle

## clamp
- `num-clamp`: Clamp a value between a minimum and a maximum

## class
Language keyword (declaration, Editors/Language/froglet-language.json).
- `class-constructor`: Declare a class with a constructor
- `recipe-bank-account`: Model a bank account that refuses overdrafts
- `recipe-inventory`: Keep an inventory with stock that cannot go below zero

## class foo : bar()
- `iface-with-base-class`: Extend a class and implement an interface at the same time

## class method
- `class-static-members`: Declare a static field and a static method

## class variable
- `class-static-members`: Declare a static field and a static method

## classmethod
- `class-named-constructor`: Add a second, named constructor

## clean
- `text-trim`: Trim whitespace from both ends

## cleanup
- `error-defer`: Make sure cleanup runs on every exit with defer
- `error-finally`: Run cleanup code whether or not an error happens

## cleartimeout
- `async-cancel-timer`: Cancel a pending sleep so it never completes

## cli arguments
- `recipe-command-line`: Parse a small command line of flags and options

## clicks
- `std-streams-throttle`: Let at most one item through per interval with throttle

## clone
- `class-copy-object`: Copy an object instead of sharing it
- `class-list-field`: Keep a list inside an object and hand out a copy
- `list-copy`: Copy a list instead of sharing it
- `list-deep-copy`: Copy a list of lists so the inner lists are not shared

## close
- `std-sync-channel-close`: Close a channel and still read what it holds
- `std-sync-channel-for-await`: Send values through a channel and read them until it closes

## closed channel
- `std-sync-channel-close`: Close a channel and still read what it holds

## closure
- `class-function-field`: Store a function in a field and call it
- `fn-closure-counter`: Keep state in a closure
- `fn-lambda`: Write a lambda (anonymous function)
- `fn-local-function`: Declare a helper function inside another function
- `fn-return-function`: Return a function from a function

## closure in loop
- `fn-loop-capture`: Capture a loop variable in a lambda

## closure in method
- `fn-capture-this`: Change an object's field from a lambda made in a method

## cmp
- `text-compare-order`: Compare two strings alphabetically (compareTo)

## code point
- `text-char-code`: Get a character's code and turn a code back into a character

## codepointat
- `text-char-at`: Get the character at an index

## coercein
- `num-clamp`: Clamp a value between a minimum and a maximum

## collect
- `list-map`: Transform every element into a new list (map)
- `std-memory-collect`: Collect garbage at a loading screen or at the end of a frame
- `std-streams-collect`: Read a whole stream into a list
- `std-streams-foreach`: Run an action for each item of a stream

## collection class
- `generic-class`: Write a generic container (no generic classes yet)

## collection member
- `class-list-field`: Keep a list inside an object and hand out a copy

## collection of objects
- `iface-list`: Keep objects of different classes in one list

## collections.counter
- `recipe-word-frequency`: Count how often each word appears in a text

## collections.deque
- `recipe-queue-simulation`: Simulate customers waiting in a queue
- `set-deque-queue`: Use a first-in, first-out queue

## collections.reverse
- `list-reverse`: Reverse a list

## collections.swap
- `list-swap`: Swap two elements of a list

## columns
- `loop-nested-grid`: Loop over the rows and cells of a grid
- `print-table-row`: Print aligned table rows

## combinations
- `loop-all-pairs`: Loop over every pair of elements once

## combine
- `map-merge-counts`: Merge two count maps by adding their values

## combine maps
- `map-merge`: Merge two maps, the second one winning

## combine sets
- `set-union-intersection`: Compute the union and intersection of two sets

## combine streams
- `std-streams-merge`: Merge several streams into one as items arrive

## comma
- `text-thousands-separator`: Format a number with thousands separators

## comma separated
- `text-join-numbers`: Join a list of numbers into a string

## command line
- `recipe-command-line`: Parse a small command line of flags and options

## command map
- `fn-map-of-functions`: Pick a function by name from a map (dispatch table)

## compact
- `null-filter-list`: Remove the nulls from a list

## companion object
- `class-static-members`: Declare a static field and a static method

## comparable
- `generic-compare`: Compare values of a generic type

## comparator
- `list-sort-by-field`: Sort a list of records by a field
- `list-sort-descending`: Sort a list in descending order
- `map-sort-by-value`: Sort a map's entries by value
- `record-sort-list`: Sort a list of records by a field
- `text-sort-by-length`: Sort strings by length
- `text-sort-ignore-case`: Sort strings alphabetically, ignoring case

## comparator.comparing
- `text-sort-by-length`: Sort strings by length

## compare
- `text-compare-order`: Compare two strings alphabetically (compareTo)

## compare lists
- `list-equal-contents`: Compare two lists by their contents

## compare objects
- `record-equality`: Compare two records by value

## compare strings
- `text-equals-ignore-case`: Compare two strings for equality, ignoring case

## compareby
- `list-sort-by-field`: Sort a list of records by a field

## compareto
- `generic-compare`: Compare values of a generic type
- `list-sort-strings-ignore-case`: Sort strings alphabetically, ignoring case
- `record-sort-list`: Sort a list of records by a field
- `text-compare-order`: Compare two strings alphabetically (compareTo)

## completablefuture
- `async-future-from`: Wrap a callback API in a Future

## completablefuture.thenaccept
- `async-then`: React to a Future's result with then

## completedfuture
- `async-future-resolved`: Return a Future without an async function

## compose
- `fn-compose`: Combine two functions into one

## composite key
- `map-record-key`: Use a pair of values as a map key
- `record-map-key`: Use a record as a map key

## compound interest
- `std-math-pow`: Raise a number to a power, for compound interest

## computed key
- `map-create-literal`: Create a map literal whose key comes from a variable

## computed property
- `iface-property`: Require a property in an interface

## computeifabsent
- `map-group-by`: Group the elements of a list by a key
- `map-nested`: Add a value to a nested map

## concat
- `list-concat`: Concatenate two lists
- `text-concatenate`: Concatenate strings

## concat all
- `list-flatten`: Flatten a list of lists

## concatenate
- `list-concat`: Concatenate two lists
- `text-concatenate`: Concatenate strings

## concatenate in loop
- `text-build-in-loop`: Build a string piece by piece in a loop (StringBuilder)

## concatenate list
- `text-join`: Join a list of strings with a separator

## concurrency
- `std-streams-map-async`: Call an async function on each item, a few at a time

## concurrency limit
- `std-sync-semaphore`: Limit how many async tasks run at once with a Semaphore

## concurrently
- `async-future-all`: Run several async calls at once and wait for all of them

## concurrentmodificationexception
- `map-update-all`: Change every value of a map

## condition loop
- `loop-while`: Repeat while a condition holds

## conditional arm
- `enum-guard`: Add a condition to a match arm (no guards)

## conditional compilation
- `std-platform-target`: Choose code for the web build or the native build

## conditional text
- `text-pluralize`: Choose singular or plural in a message

## config line
- `text-key-value`: Split "key=value" text at the first separator

## console.log
- `print-several-values`: Print several values on one line
- `print-values`: See what print shows for each kind of value

## console.log array
- `print-list`: Print a list, with quotes around its strings

## const
Language keyword (declaration, Editors/Language/froglet-language.json).
Examples that write it (text match): `std-parallel-pool`.

## const member
- `class-readonly-field`: Make a field read-only after construction

## constant
- `std-math-pi`: Use the constant pi for the area and circumference of a circle

## constants
- `enum-plain`: Declare a simple enum

## constrain
- `num-clamp`: Clamp a value between a minimum and a maximum

## constructor
- `class-constructor`: Declare a class with a constructor

## constructor overloads
- `class-init-defaults`: Give constructor parameters default values and pass them by name

## consume
- `std-streams-foreach`: Run an action for each item of a stream

## container
- `generic-class`: Write a generic container (no generic classes yet)

## contains
- `list-contains`: Check whether a list contains a value
- `map-contains-key`: Check whether a map has a key
- `set-membership`: Check membership quickly with a set built from a list
- `text-contains`: Check whether a string contains another

## contains ignore case
- `text-contains-ignore-case`: Check whether a string contains another, ignoring case

## containskey
- `map-contains-key`: Check whether a map has a key
- `map-get-nullable`: Tell a missing key from a stored default value

## contentequals
- `list-equal-contents`: Compare two lists by their contents
- `record-list-field`: Compare records that hold lists

## continuation
- `async-then`: React to a Future's result with then

## continue
Language keyword (control, Editors/Language/froglet-language.json).
- `loop-continue`: Skip some passes of a loop

## continuous compounding
- `std-math-exp`: Compute e to a power, for continuous growth

## conversion
- `num-int-to-float`: Store a whole number as a Float

## convert
- `text-number-to-string`: Convert a number to a string
- `text-parse-int`: Parse an integer from a string

## convert each
- `list-map`: Transform every element into a new list (map)

## convert error
- `error-result-to-throw`: Turn a Result into a thrown error

## copy
- `class-copy-object`: Copy an object instead of sharing it
- `list-copy`: Copy a list instead of sharing it
- `record-with`: Change one field of a record (copy with a change)

## copy between threads
- `std-parallel-immutable-results`: Return values a worker can hand back

## copy constructor
- `class-copy-object`: Copy an object instead of sharing it

## copy list
- `text-sort`: Sort a list of strings

## copy then sort
- `list-sort-copy`: Sort a copy without changing the original

## copy()
- `record-with`: Change one field of a record (copy with a change)

## copy.deepcopy
- `list-deep-copy`: Copy a list of lists so the inner lists are not shared

## copyofrange
- `list-slice`: Take part of a list (slice)

## core
- `std-workers-affinity`: Ask for a worker to run on a performance core

## coroutine
- `async-declare`: Declare an async function and get its value

## coroutinescope
- `async-pool-together`: Run two independent computations at the same time

## cos
- `std-math-sin-cos`: Find a point on a circle with sine and cosine

## cosine
- `std-math-sin-cos`: Find a point on a circle with sine and cosine

## count
- `list-is-empty`: Create an empty list and test whether it is empty
- `map-counter`: Count occurrences with a map

## count characters
- `text-length`: Get the length of a string

## count occurrences
- `text-count-occurrences`: Count how many times a substring occurs

## count substring
- `text-count-occurrences`: Count how many times a substring occurs

## count votes
- `recipe-vote-tally`: Tally votes and find the winner, ties included

## count words
- `text-word-count`: Count the words in a sentence

## countdown
- `loop-backwards`: Count down from 5 to 1
- `num-range-step-down`: Count down, or count by steps

## counter
- `class-map-field`: Count things in a map held by an object
- `fn-closure-counter`: Keep state in a closure
- `loop-accumulate`: Keep a running total across a loop
- `map-counter`: Count occurrences with a map
- `recipe-word-frequency`: Count how often each word appears in a text

## counter addition
- `map-merge-counts`: Merge two count maps by adding their values

## counter.most_common
- `recipe-vote-tally`: Tally votes and find the winner, ties included

## counting
- `enum-collections`: Use enum values in lists, maps and sets

## crash
- `error-uncaught`: What happens after an error nobody catches
- `std-actors-exited`: Catch the error of an actor nobody supervises

## csv
- `text-split`: Split a string on a separator

## cube
- `num-int-power`: Raise an integer to a power

## cumulative
- `loop-accumulate`: Keep a running total across a loop

## cumulative sum
- `recipe-running-total`: Compute running totals and a moving average of a list

## currency
- `num-money-cents`: Add money amounts without Float errors

## currying
- `fn-return-function`: Return a function from a function

## custom error type
- `error-enum-errors`: Describe the possible errors with an enum

## custom exception
- `error-custom-class`: Define your own error type

## cut
- `text-substring`: Take a substring between two positions

## cut off
- `text-truncate-ellipsis`: Shorten a string with an ellipsis

## cut prefix
- `text-remove-prefix`: Remove a prefix from a string

## data class
- `class-equals-hashcode`: Compare two objects by value (equals and hashCode)
- `record-declare`: Declare a record (an immutable data type)
- `record-equality`: Compare two records by value

## data class copy
- `record-nested`: Update a field inside a nested record

## data class key
- `map-record-key`: Use a pair of values as a map key

## data class tostring
- `print-record`: Print a record with its field names

## data exception
- `error-fields-constructor`: Declare an error with fields and no constructor

## dataclass
- `record-declare`: Declare a record (an immutable data type)

## dataclass repr
- `print-record`: Print a record with its field names

## dataclasses.replace
- `record-with`: Change one field of a record (copy with a change)

## deadline
- `async-timeout`: Give up on a slow async call after a timeout

## deadlock
- `std-workers-channel`: Send values from a worker thread over a WorkerChannel

## debounce
- `std-streams-debounce`: Keep only the last item of each burst with debounce

## debug output
- `print-object`: Make an object print nicely (toString)

## debug print
- `print-record`: Print a record with its field names

## decimal
- `num-money-cents`: Add money amounts without Float errors
- `text-parse-float`: Parse a decimal number from a string

## decimal point
- `num-float-list`: Make a list of Floats from whole numbers

## decimals
- `print-float`: Print a Float with its decimals (3.0, not 3)

## deconstruct
- `record-match`: Match on the fields of a record

## decrement
- `num-range-step-down`: Count down, or count by steps

## dedicated pool
- `std-parallel-pool`: Run parallel calls on a dedicated pool of workers

## deduplicate
- `list-distinct`: Remove duplicates from a list, keeping the order

## deep compare
- `record-list-field`: Compare records that hold lists

## deep copy
- `list-deep-copy`: Copy a list of lists so the inner lists are not shared

## deep equal
- `list-equal-contents`: Compare two lists by their contents

## deep equality
- `record-list-field`: Compare records that hold lists

## deep match
- `enum-nested-pattern`: Match a record inside an enum payload

## deep update
- `record-nested`: Update a field inside a nested record

## deepclone
- `list-deep-copy`: Copy a list of lists so the inner lists are not shared

## deepcopy
- `list-deep-copy`: Copy a list of lists so the inner lists are not shared

## def
- `fn-declare`: Declare a function with typed parameters and a return type

## default
- `null-default`: Use a default value when a value is null
- `print-null`: Print a value that may be null

## default arguments
- `class-init-defaults`: Give constructor parameters default values and pass them by name

## default method
- `iface-default-method`: Share a method body between implementations (no default methods)

## default parameter
- `fn-default-params`: Give a parameter a default value

## default value
- `class-field-defaults`: Give class fields default values
- `fn-default-params`: Give a parameter a default value
- `map-get-missing`: Read a key that may be missing
- `record-optional-field`: Give a record an optional field
- `text-default-if-null`: Use a default when a string is null

## defaultdict
- `class-map-field`: Count things in a map held by an object

## defaultdict(int)
- `map-counter`: Count occurrences with a map

## defaultdict(list)
- `map-group-by`: Group the elements of a list by a key

## defensive copy
- `class-list-field`: Keep a list inside an object and hand out a copy

## defer
Language keyword (control, Editors/Language/froglet-language.json).
- `error-defer`: Make sure cleanup runs on every exit with defer

## degrees
- `std-math-sin-cos`: Find a point on a circle with sine and cosine

## del
- `list-remove-at`: Remove elements at given positions
- `map-remove`: Remove a key and use its value

## delay
- `async-sleep`: Wait for a while inside an async function

## delegate
- `class-function-field`: Store a function in a field and call it
- `fn-method-callback`: Pass an object's method as a callback

## delete
- `list-remove-at`: Remove elements at given positions
- `map-remove`: Remove a key and use its value

## delete in loop
- `loop-remove-while-looping`: Remove elements of a list while walking it

## delete item
- `list-remove-value`: Remove a value from a list

## delete matching
- `list-remove-matching`: Remove every element that matches a condition

## delimiter
- `text-join`: Join a list of strings with a separator
- `text-split`: Split a string on a separator

## delimiters
- `text-between`: Extract the text between two markers

## deque
- `recipe-queue-simulation`: Simulate customers waiting in a queue
- `set-deque-queue`: Use a first-in, first-out queue
- `set-deque-window`: Keep only the last n values (a sliding window)

## dequeue
- `set-deque-queue`: Use a first-in, first-out queue

## derived class
- `class-inheritance`: Extend a base class and call its constructor

## descending
- `list-sort-descending`: Sort a list in descending order

## describe
- `print-object`: Make an object print nicely (toString)

## description
- `class-tostring`: Control how an object prints (toString)

## destructuring
- `enum-match-literal`: Match on specific payload values
- `enum-nested-pattern`: Match a record inside an enum payload
- `list-swap`: Swap two elements of a list
- `record-match`: Match on the fields of a record
- `record-return-several`: Return several values from a function

## destructuring import
- `module-import-names`: Import a few names from a module

## detach
- `async-detach`: Start an async task in the background and carry on
- `async-entry-point`: Start async code from the top level of a file
- `async-unobserved-error`: Handle the error of a task you do not await

## device type
- `std-platform-form`: Adapt a layout to a phone, a tablet or a desktop

## dict
- `map-create-literal`: Create a map literal whose key comes from a variable

## dict comprehension
- `map-filter`: Keep the entries of a map that match a condition
- `map-transform-values`: Build a new map with transformed values

## dict(zip())
- `map-from-two-lists`: Build a map from a list of keys and a list of values

## dict.get
- `map-get-missing`: Read a key that may be missing

## dict.items
- `map-iterate`: Iterate over a map's keys and values

## dictionary
- `class-map-field`: Count things in a map held by an object
- `enum-collections`: Use enum values in lists, maps and sets
- `map-create-literal`: Create a map literal whose key comes from a variable
- `print-map-entries`: Print each key and value of a map

## dictionary key
- `record-map-key`: Use a record as a map key

## difference
- `set-difference`: Remove from a set the values another set holds

## dig
- `null-safe-chain`: Chain lookups that may each be missing

## digit count
- `std-math-log10`: Count the digits of a number with a base-10 logarithm

## digit sum
- `num-digit-sum`: Sum the digits of an integer

## digits
- `num-digit-sum`: Sum the digits of an integer

## dijkstra
- `set-priority-queue`: Take items in priority order (priority queue)

## direction
- `std-math-atan2`: Get the angle of a vector with atan2

## discard
- `map-remove`: Remove a key and use its value

## discriminated union
- `enum-payload`: Give enum cases values (payloads)

## dispatch on string
- `text-match-string`: Switch on a string value

## dispatch table
- `fn-map-of-functions`: Pick a function by name from a map (dispatch table)

## display
- `null-print`: Print a value that may be null
- `print-values`: See what print shows for each kind of value

## dispose
- `std-streams-cancel`: Stop reading a stream so its producer stops

## distance
- `num-square-root`: Compute a square root or a distance
- `std-math-hypot`: Measure the length of a vector without overflow
- `std-math-sqrt`: Compute a square root, for the distance between two points

## distinct
- `list-distinct`: Remove duplicates from a list, keeping the order

## distinct()
- `list-distinct`: Remove duplicates from a list, keeping the order

## div_euclid
- `num-floor-division`: Divide negative integers rounding down (floor division)

## divide
- `list-average`: Compute the average of a list of integers
- `num-average`: Compute the average of a list of integers

## divide by zero
- `num-division-by-zero`: Divide without crashing when the divisor is zero

## divide work
- `std-workers-bands`: Split a range of rows evenly between workers

## division by zero
- `num-division-by-zero`: Divide without crashing when the divisor is zero

## divmod
- `num-divmod`: Split a quantity into quotient and remainder (minutes and seconds)

## do while
- `loop-while`: Repeat while a condition holds

## dollar sign
- `text-escapes`: Put quotes, tabs, backslashes or a dollar sign in a string

## done
- `std-sync-channel-next`: Read a channel step by step with next() and Received

## double
- `num-int-to-float`: Store a whole number as a Float

## double formatting
- `print-float`: Print a Float with its decimals (3.0, not 3)

## double release
- `std-sync-permit-release`: Give a permit back by hand and count free permits

## double.isnan
- `num-nan`: Check whether a Float is NaN

## double.parsedouble
- `text-parse-float`: Parse a decimal number from a string

## downcast
- `class-type-test`: Check an object's class at run time (is, as?, match)
- `iface-type-test`: Check whether a value implements an interface
- `null-safe-cast`: Cast a value only when it has the right type

## downto
- `loop-backwards`: Count down from 5 to 1
- `num-range-step-down`: Count down, or count by steps

## drain
- `std-sync-channel-close`: Close a channel and still read what it holds

## drop
- `std-store-policy`: Choose what a reload does with removed or retyped fields
- `std-streams-throttle`: Let at most one item through per interval with throttle
- `text-substring-from`: Get the rest of a string from a position

## drop when full
- `std-sync-channel-trysend`: Offer a value to a full channel without waiting

## duck typing
- `iface-implement`: Declare an interface and implement it in a class

## duplicate
- `list-copy`: Copy a list instead of sharing it
- `text-repeat`: Repeat a string N times

## duration
- `async-sleep`: Wait for a while inside an async function

## dynamic cast
- `iface-type-test`: Check whether a value implements an interface
- `null-safe-cast`: Cast a value only when it has the right type

## dynamic dispatch
- `class-override`: Override a method in a subclass

## dynamic programming
- `fn-recursion`: Write a recursive function (and memoize it)

## e
- `std-math-exp`: Compute e to a power, for continuous growth

## each word
- `text-title-case`: Capitalize every word of a sentence

## early return
- `error-question-mark`: Pass an error up to the caller with ?
- `null-check`: Check for null before using a value

## efficiency
- `std-workers-affinity`: Ask for a worker to run on a performance core

## either
- `error-result`: Return a success or an error value (Result)

## election
- `recipe-vote-tally`: Tally votes and find the winner, ties included

## elementatornull
- `list-safe-index`: Read an index that may be out of range

## ellipsis
- `text-truncate-ellipsis`: Shorten a string with an ellipsis

## else
Language keyword (control, Editors/Language/froglet-language.json).
Examples that write it (text match): `num-abs`, `text-pluralize`, `loop-remove-while-looping` and 19 more.

## elvis
- `null-default`: Use a default value when a value is null
- `text-default-if-null`: Use a default when a string is null

## elvis operator
- `class-nullable-field`: Declare a field that may be null

## elvis throw
- `error-throw-expression`: Fail when a value is missing

## emit
Language keyword (control, Editors/Language/froglet-language.json).
- `std-streams-generate`: Produce a stream from an async function with generate and push

## empty array
- `list-is-empty`: Create an empty list and test whether it is empty

## empty dict
- `map-is-empty`: Check whether a map is empty

## empty line
- `print-empty-line`: Print an empty line

## empty list
- `class-field-defaults`: Give class fields default values
- `list-is-empty`: Create an empty list and test whether it is empty
- `list-min-max`: Find the smallest and largest value of a list
- `num-min-max`: Find the smallest and largest value (of a list too)

## empty map
- `map-is-empty`: Check whether a map is empty

## empty string
- `null-vs-empty`: Tell an absent value from an empty string
- `text-is-blank`: Check whether a string is empty or only spaces

## encapsulation
- `class-list-field`: Keep a list inside an object and hand out a copy
- `class-private-field`: Make a field private

## end of list
- `list-last-n`: Take the last n elements of a list
- `list-negative-index`: Read and write the last element of a list

## end of stream
- `std-sync-channel-close`: Close a channel and still read what it holds

## end of string
- `text-last-n`: Take the last N characters of a string

## end=''
- `print-same-line`: Print in a loop without a line break each time

## endswith
- `text-starts-ends-with`: Check whether a string starts or ends with something

## enqueue
- `set-deque-queue`: Use a first-in, first-out queue

## ensure
- `error-finally`: Run cleanup code whether or not an error happens

## entries
- `enum-all-values`: List every value of an enum
- `loop-with-index`: Loop over a list with the index of each element
- `map-iterate`: Iterate over a map's keys and values
- `map-keys-values-list`: Get the keys and the values of a map as lists
- `print-map-entries`: Print each key and value of a map

## entries sort
- `map-sort-by-value`: Sort a map's entries by value

## entry point
- `async-entry-point`: Start async code from the top level of a file

## entryset
- `map-iterate`: Iterate over a map's keys and values

## enum
Language keyword (declaration, Editors/Language/froglet-language.json).
- `enum-plain`: Declare a simple enum
- `recipe-state-machine`: Write a small state machine with an enum and match
- `std-store-policy`: Choose what a reload does with removed or retyped fields

## enum cases
- `enum-match`: Handle every case of an enum with match

## enum class
- `enum-plain`: Declare a simple enum

## enum from string
- `enum-text`: Turn an enum into text and back

## enum function
- `enum-no-methods`: Add a method to an enum

## enum list
- `enum-all-values`: List every value of an enum

## enum map
- `enum-collections`: Use enum values in lists, maps and sets

## enum method
- `enum-no-methods`: Add a method to an enum

## enum name
- `enum-text`: Turn an enum into text and back
- `print-enum`: Print an enum value with its type name

## enum payload
- `enum-payload`: Give enum cases values (payloads)

## enum set
- `enum-collections`: Use enum values in lists, maps and sets

## enum with fields
- `enum-no-methods`: Add a method to an enum

## enum.getvalues
- `enum-all-values`: List every value of an enum

## enum.parse
- `enum-text`: Turn an enum into text and back

## enumerable.range
- `loop-sum-range`: Sum the integers from 1 to n

## enumerable.zip
- `loop-two-lists`: Loop over two lists together

## enumerate
- `loop-list-indexes`: Loop over the indexes of a list
- `loop-with-index`: Loop over a list with the index of each element
- `text-walk-characters`: Loop over the characters of a string

## enumeration
- `enum-plain`: Declare a simple enum

## enummap
- `enum-collections`: Use enum values in lists, maps and sets

## environment.osversion
- `std-platform-name`: Find out which operating system the program runs on

## epsilon
- `num-float-compare`: Compare two Floats for equality
- `std-math-abs`: Compare two Floats within a tolerance with abs

## equality
- `record-equality`: Compare two records by value

## equals
- `class-equals-hashcode`: Compare two objects by value (equals and hashCode)
- `list-equal-contents`: Compare two lists by their contents
- `map-record-key`: Use a pair of values as a map key
- `record-equality`: Compare two records by value
- `text-equals-ignore-case`: Compare two strings for equality, ignoring case

## equalsignorecase
- `text-contains-ignore-case`: Check whether a string contains another, ignoring case
- `text-equals-ignore-case`: Compare two strings for equality, ignoring case

## erlang
- `std-actors-spawn-send`: Start an actor and send it messages

## err
- `async-then`: React to a Future's result with then
- `async-unobserved-error`: Handle the error of a task you do not await
- `error-result`: Return a success or an error value (Result)
- `recipe-bank-account`: Model a bank account that refuses overdrafts
- `recipe-inventory`: Keep an inventory with stock that cannot go below zero
- `std-parallel-map-results`: Keep going when some elements fail, with mapResults

## error
- `error-throw-catch`: Throw an error and catch it

## error class
- `error-custom-class`: Define your own error type

## error codes
- `error-enum-errors`: Describe the possible errors with an enum
- `error-runtime-errors`: Catch built-in run-time errors (index, division by zero)

## error data
- `error-fields-constructor`: Declare an error with fields and no constructor

## error enum
- `error-enum-errors`: Describe the possible errors with an enum

## error handling
- `async-try-catch`: Catch the error of an async call
- `async-unobserved-error`: Handle the error of a task you do not await
- `error-throw-catch`: Throw an error and catch it
- `std-actors-exited`: Catch the error of an actor nobody supervises

## error in thread
- `std-workers-spawn-join`: Run a function on another thread and wait for its result

## error propagation
- `error-question-mark`: Pass an error up to the caller with ?

## error type
- `error-custom-class`: Define your own error type

## error value
- `error-result`: Return a success or an error value (Result)

## escalate
- `std-actors-gave-up`: Find out that a Supervisor gave up

## escape
- `text-escapes`: Put quotes, tabs, backslashes or a dollar sign in a string

## euclidean
- `std-math-sqrt`: Compute a square root, for the distance between two points

## euler
- `std-math-exp`: Compute e to a power, for continuous growth

## even
- `num-even-odd`: Check whether a number is even or odd

## event
Language keyword (declaration, Editors/Language/froglet-language.json).
No verified example writes it.

## event handler
- `class-function-field`: Store a function in a field and call it

## every
Listed under futureKeywords in Editors/Language/froglet-language.json.
No verified example writes it.

## every other
- `loop-step`: Count by twos from 0 to 10

## every pair
- `loop-all-pairs`: Loop over every pair of elements once

## exact width
- `num-byte-overflow`: Add to a Byte (UInt8) past 255

## except
- `set-difference`: Remove from a set the values another set holds

## except clauses
- `error-typed-catch`: Catch different error types differently

## exception
- `async-try-catch`: Catch the error of an async call
- `error-throw-catch`: Throw an error and catch it

## exception fields
- `error-fields-constructor`: Declare an error with fields and no constructor

## exception hierarchy
- `error-typed-catch`: Catch different error types differently

## exception to value
- `error-throw-to-result`: Turn a thrown error into a Result

## exchange
- `list-swap`: Swap two elements of a list

## exclude
Language keyword (declaration, Editors/Language/froglet-language.json).
- `module-exclude-std`: Use only the standard-library names you list

## exclusive
- `loop-range-exclusive`: Loop over the numbers from 1 to 5

## executors.newfixedthreadpool
- `std-parallel-pool`: Run parallel calls on a dedicated pool of workers

## exhaustive
- `enum-match`: Handle every case of an enum with match

## exists
- `list-contains`: Check whether a list contains a value

## exit both loops
- `loop-nested-exit`: Leave two nested loops at once

## exit loop
- `loop-break`: Stop a loop at the first match

## exit signal
- `std-actors-exited`: Catch the error of an actor nobody supervises

## exited
- `std-actors-exited`: Catch the error of an actor nobody supervises
- `std-actors-gave-up`: Find out that a Supervisor gave up

## exp
- `std-math-exp`: Compute e to a power, for continuous growth

## expect
- `error-result-to-throw`: Turn a Result into a thrown error
- `error-throw-expression`: Fail when a value is missing
- `null-require`: Turn a nullable value into a non-null one, or fail

## expected failure
- `error-result`: Return a success or an error value (Result)

## explicit imports
- `module-exclude-std`: Use only the standard-library names you list

## explicit type argument
- `generic-explicit-type`: Give a generic function's type argument explicitly

## explode
- `text-split`: Split a string on a separator

## exponent
- `num-int-power`: Raise an integer to a power
- `print-large-small-float`: Print a very large or very small Float without an exponent
- `std-math-pow`: Raise a number to a power, for compound interest

## exponential
- `std-math-exp`: Compute e to a power, for continuous growth

## export
Language keyword (declaration, Editors/Language/froglet-language.json).
No verified example writes it.

## expression
- `text-interpolate-expression`: Put an expression inside a string template

## expression tree
- `enum-recursive`: Build a recursive data type (an expression tree)

## extend
- `list-concat`: Concatenate two lists

## extend behaviour
- `class-super-method`: Call the parent's version of an overridden method

## extends
Language keyword (declaration, Editors/Language/froglet-language.json).
- `class-inheritance`: Extend a base class and call its constructor
- `iface-extends`: Make one interface extend another

## extends and implements
- `iface-with-base-class`: Extend a class and implement an interface at the same time

## extends error
- `error-custom-class`: Define your own error type

## extension
- `enum-no-methods`: Add a method to an enum

## extname
- `text-file-extension`: Get a file's extension (the text after the last dot)

## extract
- `text-between`: Extract the text between two markers

## f-string
- `text-interpolate`: Insert variables into a string (string interpolation)
- `text-interpolate-expression`: Put an expression inside a string template

## f-string :.2f
- `num-fixed-decimals`: Show a number with a fixed number of decimals

## fabs
- `std-math-abs`: Compare two Floats within a tolerance with abs

## factory method
- `class-named-constructor`: Add a second, named constructor

## fahrenheit
- `recipe-temperature-table`: Print a conversion table with a stepped loop

## fallback
- `text-default-if-null`: Use a default when a string is null

## false
Language keyword (literals, Editors/Language/froglet-language.json).
Examples that write it (text match): `class-this-required`, `class-field-defaults`, `text-palindrome` and 8 more.

## falsy
- `null-vs-empty`: Tell an absent value from an empty string

## fan-in
- `std-streams-merge`: Merge several streams into one as items arrive

## fault tolerance
- `std-actors-supervisor`: Restart an actor that fails with a Supervisor

## fibonacci
- `fn-recursion`: Write a recursive function (and memoize it)

## field
- `std-store-fields`: Build store fields from a flat list of name, type and value

## field access
- `class-this-required`: Read and change a field inside a method

## field default
- `class-field-defaults`: Give class fields default values

## field in interface
- `iface-property`: Require a property in an interface

## field names
- `print-record`: Print a record with its field names

## fields
- `class-constructor`: Declare a class with a constructor

## fieldsof
- `std-store-fields`: Build store fields from a flat list of name, type and value

## fifo
- `recipe-queue-simulation`: Simulate customers waiting in a queue
- `set-deque-queue`: Use a first-in, first-out queue

## file extension
- `text-file-extension`: Get a file's extension (the text after the last dot)

## filename
- `text-file-extension`: Get a file's extension (the text after the last dot)

## fill
- `list-fill-n`: Create a list holding n copies of a value
- `text-pad-left`: Pad a string on the left to a width (padStart)

## filter
- `generic-higher-order`: Write a generic function that takes a function
- `list-filter`: Keep the elements that match a condition (filter)
- `std-streams-filter`: Keep only some items of a stream with filter

## filter in loop
- `loop-continue`: Skip some passes of a loop

## filter in place
- `list-remove-matching`: Remove every element that matches a condition
- `loop-remove-while-looping`: Remove elements of a list while walking it

## filter map
- `map-filter`: Keep the entries of a map that match a condition

## filter none
- `null-filter-list`: Remove the nulls from a list

## filter()
- `list-filter`: Keep the elements that match a condition (filter)

## filterkeys
- `map-filter`: Keep the entries of a map that match a condition

## filternotnull
- `null-filter-list`: Remove the nulls from a list

## filtervalues
- `map-filter`: Keep the entries of a map that match a condition

## final
- `class-readonly-field`: Make a field read-only after construction

## finally
Language keyword (control, Editors/Language/froglet-language.json).
- `error-defer`: Make sure cleanup runs on every exit with defer
- `error-finally`: Run cleanup code whether or not an error happens

## find
- `generic-nullable-result`: Return "nothing found" from a generic function
- `list-find-first`: Find the first element that matches a condition
- `text-contains`: Check whether a string contains another
- `text-indexof`: Find the position of a substring

## find actor
- `std-actors-lookup`: Find a running actor by its name

## find index
- `list-index-of`: Find the position of a value in a list
- `null-return-none`: Return null when a function has no result

## find last
- `text-last-index-of`: Find the last occurrence of a substring

## find()
- `list-find-first`: Find the first element that matches a condition

## findindex
- `list-index-of`: Find the position of a value in a list

## finite state machine
- `recipe-state-machine`: Write a small state machine with an enum and match

## fire and forget
- `async-detach`: Start an async task in the background and carry on
- `async-entry-point`: Start async code from the top level of a file
- `async-unobserved-error`: Handle the error of a task you do not await

## first
- `list-find-first`: Find the first element that matches a condition

## first character
- `text-char-at`: Get the character at an index

## first letter uppercase
- `text-capitalize`: Capitalize the first letter of a string

## first match
- `loop-break`: Stop a loop at the first match

## first matching
- `list-find-first`: Find the first element that matches a condition

## first n
- `list-take-first-n`: Take the first n elements, even when the list is shorter
- `std-streams-take`: Take the first few matching items of a stream

## first n characters
- `text-first-n`: Take the first N characters of a string, even a short one

## first occurrence
- `text-replace-first`: Replace only the first occurrence

## first to finish
- `async-future-any`: Use whichever async call finishes first

## first-class function
- `fn-pass-named-function`: Pass a named function as an argument

## firstordefault
- `list-find-first`: Find the first element that matches a condition

## firstornull
- `generic-nullable-result`: Return "nothing found" from a generic function
- `list-find-first`: Find the first element that matches a condition

## flags
- `recipe-command-line`: Parse a small command line of flags and options

## flat
- `list-flatten`: Flatten a list of lists

## flatmap
- `list-flatten`: Flatten a list of lists

## flatmapmerge
- `std-streams-map-async`: Call an async function on each item, a few at a time

## flatten
- `list-flatten`: Flatten a list of lists

## flet2032
- `async-unobserved-error`: Handle the error of a task you do not await
- `std-actors-exited`: Catch the error of an actor nobody supervises

## flet2040
- `std-parallel-immutable-results`: Return values a worker can hand back

## flip dict
- `map-invert`: Invert a map (swap keys and values)

## float
- `list-average`: Compute the average of a list of integers
- `num-average`: Compute the average of a list of integers

## float comparison
- `std-math-abs`: Compare two Floats within a tolerance with abs

## float equality
- `num-float-compare`: Compare two Floats for equality

## float literal
- `num-float-list`: Make a list of Floats from whole numbers

## float()
- `num-int-to-float`: Store a whole number as a Float
- `text-parse-float`: Parse a decimal number from a string

## floating point compare
- `num-float-compare`: Compare two Floats for equality

## floating point error
- `num-money-cents`: Add money amounts without Float errors

## floor
- `num-floor-ceil`: Round down (floor) and up (ceil)
- `set-sorted-set`: Keep values sorted and find the nearest one
- `std-math-floor`: Round down with floor, for the grid cell of a position

## floor division
- `num-floor-division`: Divide negative integers rounding down (floor division)

## floordiv
- `num-divmod`: Split a quantity into quotient and remainder (minutes and seconds)
- `num-floor-division`: Divide negative integers rounding down (floor division)

## floormod
- `num-modulo-negative`: Wrap a negative number into a range (positive modulo)

## flow builder
- `std-streams-generate`: Produce a stream from an async function with generate and push

## flow from channel
- `std-streams-from-channel`: Turn a channel into a stream

## flow.collect
- `std-streams-foreach`: Run an action for each item of a stream

## flow.filter
- `std-streams-filter`: Keep only some items of a stream with filter

## flow.map
- `std-streams-map`: Transform every item of a stream with map

## flow.merge
- `std-streams-merge`: Merge several streams into one as items arrive

## flow.take
- `std-streams-take`: Take the first few matching items of a stream

## flow.tolist
- `std-streams-collect`: Read a whole stream into a list

## fn
- `fn-declare`: Declare a function with typed parameters and a return type

## fold
- `error-match-result`: Get the value out of a Result
- `fn-list-of-functions`: Keep functions in a list and run them in order
- `list-fold`: Combine all elements into one value (fold, reduce)
- `list-sum`: Sum the numbers of a list

## foldleft
- `list-fold`: Combine all elements into one value (fold, reduce)

## for
Language keyword (control, Editors/Language/froglet-language.json).
Examples that write it (text match): `loop-range-exclusive`, `loop-step`, `num-range-step-down` and 110 more.

## for (k, v in map)
- `print-map-entries`: Print each key and value of a map

## for await
- `std-sync-channel-for-await`: Send values through a channel and read them until it closes

## for char in string
- `loop-string-chars`: Loop over the characters of a string

## for each
- `loop-for-each`: Loop over the elements of a list
- `std-parallel-for-each`: Check every element on the pool and stop at the first failure
- `std-streams-foreach`: Run an action for each item of a stream

## for each assign
- `list-update-in-place`: Change every element of a list in place

## for each char
- `text-walk-characters`: Loop over the characters of a string

## for i
- `loop-list-indexes`: Loop over the indexes of a list
- `loop-range-exclusive`: Loop over the numbers from 1 to 5
- `loop-with-index`: Loop over a list with the index of each element

## for i in range
- `num-range-inclusive`: Loop from 1 to N, N included

## for in
- `loop-for-each`: Loop over the elements of a list

## for in for
- `loop-nested-grid`: Loop over the rows and cells of a grid

## for in null
- `null-optional-loop`: Loop over a list that may be null

## for key value
- `map-iterate`: Iterate over a map's keys and values

## for loop
- `loop-range-exclusive`: Loop over the numbers from 1 to 5
- `num-range-inclusive`: Loop from 1 to N, N included
- `recipe-temperature-table`: Print a conversion table with a stepped loop

## for loop backwards
- `num-range-step-down`: Count down, or count by steps

## for of
- `loop-for-each`: Loop over the elements of a list

## force unwrap
- `null-require`: Turn a nullable value into a non-null one, or fail

## foreach
- `loop-for-each`: Loop over the elements of a list
- `map-iterate`: Iterate over a map's keys and values
- `print-map-entries`: Print each key and value of a map
- `std-streams-foreach`: Run an action for each item of a stream

## foreachindexed
- `loop-with-index`: Loop over a list with the index of each element

## fork join
- `async-pool-together`: Run two independent computations at the same time
- `std-parallel-all`: Run a few different tasks at once and get every result

## form factor
- `std-platform-form`: Adapt a layout to a phone, a tablet or a desktop

## format
- `print-large-small-float`: Print a very large or very small Float without an exponent
- `text-interpolate`: Insert variables into a string (string interpolation)
- `text-interpolate-expression`: Put an expression inside a string template

## format decimals
- `num-fixed-decimals`: Show a number with a fixed number of decimals

## format list
- `list-join-numbers`: Join a list of numbers into a string

## format number
- `text-number-to-string`: Convert a number to a string
- `text-thousands-separator`: Format a number with thousands separators
- `text-zero-pad-number`: Format a number with leading zeros

## format width
- `print-table-row`: Print aligned table rows

## fraction
- `num-percent`: Compute a percentage with integers

## frame budget
- `std-memory-collect`: Collect garbage at a loading screen or at the end of a frame

## frequency
- `enum-collections`: Use enum values in lists, maps and sets
- `map-counter`: Count occurrences with a map
- `text-count-occurrences`: Count how many times a substring occurs

## from import
- `module-import-names`: Import a few names from a module

## from index
- `text-substring-from`: Get the rest of a string from a position

## from module import *
- `module-include-all`: Bring every function of a module into scope

## fromchannel
- `std-streams-from-channel`: Turn a channel into a stream

## fromcharcode
- `text-char-code`: Get a character's code and turn a code back into a character

## fromentries
- `map-from-two-lists`: Build a map from a list of keys and a list of values

## frontier
- `loop-growing-list`: Loop over a list that grows during the loop (work list)

## fsm
- `recipe-state-machine`: Write a small state machine with an enum and match

## fun
Language keyword (declaration, Editors/Language/froglet-language.json).
Examples that write it (text match): `num-even-odd`, `num-abs`, `module-exclude-std` and 239 more.

## func
- `class-function-field`: Store a function in a field and call it
- `fn-declare`: Declare a function with typed parameters and a return type
- `fn-function-type`: Take a function as a parameter

## func<t, bool>
- `generic-higher-order`: Write a generic function that takes a function

## function
- `fn-declare`: Declare a function with typed parameters and a return type

## function composition
- `fn-compose`: Combine two functions into one

## function factory
- `fn-closure-counter`: Keep state in a closure
- `fn-return-function`: Return a function from a function

## function field
- `class-function-field`: Store a function in a field and call it

## function literal
- `fn-lambda`: Write a lambda (anonymous function)

## function map
- `fn-map-of-functions`: Pick a function by name from a map (dispatch table)

## function reference
- `fn-pass-named-function`: Pass a named function as an argument

## function type
- `fn-function-type`: Take a function as a parameter

## function<t, r>
- `fn-function-type`: Take a function as a parameter

## functools.reduce
- `list-fold`: Combine all elements into one value (fold, reduce)

## future
- `async-declare`: Declare an async function and get its value
- `async-then`: React to a Future's result with then
- `async-try-catch`: Catch the error of an async call
- `async-unobserved-error`: Handle the error of a task you do not await

## future.all
- `async-future-all`: Run several async calls at once and wait for all of them

## future.any
- `async-future-any`: Use whichever async call finishes first
- `async-timeout`: Give up on a slow async call after a timeout

## future.cancel
- `async-cancel-timer`: Cancel a pending sleep so it never completes

## future.failed
- `async-future-resolved`: Return a Future without an async function

## future.from
- `async-future-from`: Wrap a callback API in a Future

## future.get
- `std-workers-join-blocking`: Wait for a worker from top-level code

## future.resolved
- `async-future-resolved`: Return a Future without an async function

## garbage collection
- `std-memory-collect`: Collect garbage at a loading screen or at the end of a frame

## gather return_exceptions
- `std-parallel-all-results`: Run tasks at once and collect each success or failure

## gauss
- `loop-sum-range`: Sum the integers from 1 to n

## gc
- `std-memory-collect`: Collect garbage at a loading screen or at the end of a frame

## gc.collect
- `std-memory-collect`: Collect garbage at a loading screen or at the end of a frame

## gen_server call
- `std-actors-call`: Ask an actor a question and wait for its answer

## generate
- `std-streams-generate`: Produce a stream from an async function with generate and push

## generate list
- `num-range-list`: Make a list of numbers from A to B by a step

## generator
- `fn-closure-counter`: Keep state in a closure
- `std-streams-generate`: Produce a stream from an async function with generate and push

## generic call
- `generic-explicit-type`: Give a generic function's type argument explicitly

## generic class
- `generic-class`: Write a generic container (no generic classes yet)

## generic constraint
- `generic-compare`: Compare values of a generic type

## generic data class
- `generic-record`: Declare a generic record

## generic enum
- `generic-enum`: Declare a generic enum

## generic lambda
- `generic-higher-order`: Write a generic function that takes a function

## generic method
- `generic-function`: Write a generic function

## generic record
- `generic-record`: Declare a generic record

## generic union
- `generic-enum`: Declare a generic enum

## generics
- `generic-function`: Write a generic function

## get
- `map-get-missing`: Read a key that may be missing
- `map-get-nullable`: Tell a missing key from a stored default value
- `null-optional-type`: Use Optional instead of a nullable type
- `null-safe-chain`: Chain lookups that may each be missing
- `null-typed-safe-call`: Call a method on a value read with get
- `std-sync-channel-receive`: Receive single values from a channel

## get char
- `text-char-at`: Get the character at an index

## get last
- `list-negative-index`: Read and write the last element of a list

## getclass
- `print-type`: Print the type of a value

## getopt
- `recipe-command-line`: Parse a small command line of flags and options

## getordefault
- `class-map-field`: Count things in a map held by an object
- `error-match-result`: Get the value out of a Result
- `map-get-missing`: Read a key that may be missing
- `null-default`: Use a default value when a value is null
- `text-default-if-null`: Use a default when a string is null

## getorelse
- `error-match-result`: Get the value out of a Result
- `list-safe-index`: Read an index that may be out of range
- `map-get-missing`: Read a key that may be missing

## getornull
- `list-safe-index`: Read an index that may be out of range
- `map-get-nullable`: Tell a missing key from a stored default value

## getorput
- `map-group-by`: Group the elements of a list by a key
- `map-nested`: Add a value to a nested map

## getorthrow
- `error-result-to-throw`: Turn a Result into a thrown error

## getter
- `class-list-field`: Keep a list inside an object and hand out a copy
- `class-private-field`: Make a field private
- `iface-property`: Require a property in an interface

## give up
- `std-actors-gave-up`: Find out that a Supervisor gave up

## global import
- `module-include-all`: Bring every function of a module into scope

## go channel
- `std-sync-channel-for-await`: Send values through a channel and read them until it closes
- `std-workers-channel`: Send values from a worker thread over a WorkerChannel

## go close
- `std-sync-channel-close`: Close a channel and still read what it holds

## goto
- `loop-nested-exit`: Leave two nested loops at once

## gpa
- `recipe-grade-book`: Average students' grades and assign letter grades

## grade book
- `recipe-grade-book`: Average students' grades and assign letter grades

## grep
- `list-filter`: Keep the elements that match a condition (filter)

## grid
- `list-grid-create`: Create a two-dimensional grid (list of lists)
- `loop-nested-grid`: Loop over the rows and cells of a grid
- `print-nested-list`: Print a nested list as a grid
- `recipe-matrix`: Multiply two matrices stored as lists of lists

## grid cell
- `std-math-floor`: Round down with floor, for the grid cell of a position

## group by
- `map-group-by`: Group the elements of a list by a key

## group by enum
- `enum-collections`: Use enum values in lists, maps and sets

## group digits
- `text-thousands-separator`: Format a number with thousands separators

## groupby
- `map-group-by`: Group the elements of a list by a key

## groupingby
- `map-group-by`: Group the elements of a list by a key
- `recipe-word-frequency`: Count how often each word appears in a text

## groupingby eachcount
- `map-counter`: Count occurrences with a map

## growing list
- `loop-growing-list`: Loop over a list that grows during the loop (work list)

## growth rate
- `std-math-log`: Take a natural logarithm, for a growth rate

## gsub
- `text-replace-all`: Replace every occurrence of a substring

## guard
- `enum-guard`: Add a condition to a match arm (no guards)
- `enum-match-variable`: Compare a payload with a variable in a match
- `null-check`: Check for null before using a value

## guard let
- `error-throw-expression`: Fail when a value is missing

## half away from zero
- `num-round-half`: Round halves (2.5, -2.5) the way you expect
- `std-math-round`: Round a Float to the nearest Int

## handle error
- `error-match-result`: Get the value out of a Result

## has
- `list-contains`: Check whether a list contains a value
- `map-contains-key`: Check whether a map has a key
- `set-membership`: Check membership quickly with a set built from a list

## has substring
- `text-contains`: Check whether a string contains another

## has_key
- `map-contains-key`: Check whether a map has a key

## hash
- `map-record-key`: Use a pair of values as a map key
- `record-map-key`: Use a record as a map key

## hashcode
- `class-equals-hashcode`: Compare two objects by value (equals and hashCode)

## hashmap
- `class-map-field`: Count things in a map held by an object
- `map-create-literal`: Create a map literal whose key comes from a variable
- `record-map-key`: Use a record as a map key

## hashset
- `set-create-add`: Create a set and add values to it

## hashset contains
- `set-membership`: Check membership quickly with a set built from a list

## hasownproperty
- `map-contains-key`: Check whether a map has a key

## hasprefix
- `text-starts-ends-with`: Check whether a string starts or ends with something

## hassuffix
- `text-starts-ends-with`: Check whether a string starts or ends with something

## hasvalue
- `null-optional-type`: Use Optional instead of a nullable type

## head
- `list-take-first-n`: Take the first n elements, even when the list is shorter
- `std-streams-take`: Take the first few matching items of a stream
- `text-first-n`: Take the first N characters of a string, even a short one

## heading
- `std-math-atan2`: Get the angle of a vector with atan2

## headline
- `text-title-case`: Capitalize every word of a sentence

## heap
- `recipe-task-priority`: Process tasks in order of priority
- `set-priority-queue`: Take items in priority order (priority queue)

## heap size
- `std-memory-pressure`: Drop a cache when the program is under memory pressure

## heapq
- `recipe-task-priority`: Process tasks in order of priority
- `set-priority-queue`: Take items in priority order (priority queue)

## height
- `std-math-tan`: Use the tangent of an angle, for the height of a tree

## helper
- `fn-local-function`: Declare a helper function inside another function

## helper method
- `class-call-own-method`: Call one method from another in the same class

## heredoc
- `text-multiline`: Write a multi-line string

## heterogeneous list
- `iface-list`: Keep objects of different classes in one list

## hidden field
- `class-private-field`: Make a field private

## higher-order
- `fn-return-function`: Return a function from a function

## higher-order function
- `fn-compose`: Combine two functions into one
- `fn-function-type`: Take a function as a parameter
- `generic-higher-order`: Write a generic function that takes a function

## histogram
- `map-counter`: Count occurrences with a map
- `recipe-word-frequency`: Count how often each word appears in a text

## history
- `set-deque-window`: Keep only the last n values (a sliding window)

## hot reload
- `std-store-change`: Migrate a store field when a reload changes its type
- `std-store-policy`: Choose what a reload does with removed or retyped fields

## how many times
- `text-count-occurrences`: Count how many times a substring occurs

## hypot
- `num-square-root`: Compute a square root or a distance
- `std-math-hypot`: Measure the length of a vector without overflow

## i < j, handshake, round robin
- `loop-all-pairs`: Loop over every pair of elements once

## iequatable
- `class-equals-hashcode`: Compare two objects by value (equals and hashCode)

## if
Language keyword (control, Editors/Language/froglet-language.json).
Examples that write it (text match): `loop-continue`, `num-abs`, `text-pluralize` and 102 more.

## if expression
- `text-pluralize`: Choose singular or plural in a message

## if not null
- `null-check`: Check for null before using a value

## ignorecase
- `text-contains-ignore-case`: Check whether a string contains another, ignoring case

## iife
- `fn-loop-capture`: Capture a loop variable in a lambda

## immutable
- `std-parallel-immutable-results`: Return values a worker can hand back
- `text-upper-lower`: Convert a string to upper or lower case

## immutable field
- `class-readonly-field`: Make a field read-only after construction

## immutable sort
- `list-sort-copy`: Sort a copy without changing the original

## immutable type
- `record-declare`: Declare a record (an immutable data type)

## immutable update
- `record-nested`: Update a field inside a nested record
- `record-with`: Change one field of a record (copy with a change)

## implements
- `iface-implement`: Declare an interface and implement it in a class
- `iface-several`: Implement several interfaces in one class

## implicit constructor
- `error-fields-constructor`: Declare an error with fields and no constructor

## implicit conversion
- `num-int-float-mix`: Multiply an Int by a Float

## implicit receiver
- `class-call-own-method`: Call one method from another in the same class

## implicit return
- `fn-void`: Write a function that returns nothing

## implicit this
- `class-this-required`: Read and change a field inside a method

## implode
- `list-join-numbers`: Join a list of numbers into a string
- `text-join`: Join a list of strings with a separator
- `text-join-numbers`: Join a list of numbers into a string

## import
Language keyword (declaration, Editors/Language/froglet-language.json).
- `module-include-alias`: Use a standard module under a short name

## import *
- `module-include-all`: Bring every function of a module into scope

## import as
- `module-include-alias`: Use a standard module under a short name

## import list
- `module-exclude-std`: Use only the standard-library names you list
- `module-import-names`: Import a few names from a module

## import names
- `module-import-names`: Import a few names from a module

## in
Language keyword (control, Editors/Language/froglet-language.json).
- `list-contains`: Check whether a list contains a value
- `map-contains-key`: Check whether a map has a key
- `set-membership`: Check membership quickly with a set built from a list
- `text-contains`: Check whether a string contains another

## in place
- `text-sort`: Sort a list of strings

## include
Language keyword (declaration, Editors/Language/froglet-language.json).
- `module-include-alias`: Use a standard module under a short name

## include all
- `module-include-all`: Bring every function of a module into scope

## includes
- `list-contains`: Check whether a list contains a value
- `text-contains`: Check whether a string contains another
- `text-contains-ignore-case`: Check whether a string contains another, ignoring case

## inclusive
- `loop-range-exclusive`: Loop over the numbers from 1 to 5
- `num-range-inclusive`: Loop from 1 to N, N included

## increment
- `loop-step`: Count by twos from 0 to 10

## index
- `text-char-at`: Get the character at an index
- `text-indexof`: Find the position of a substring

## index and value
- `loop-with-index`: Loop over a list with the index of each element

## index error
- `list-safe-index`: Read an index that may be out of range

## index from end
- `list-negative-index`: Read and write the last element of a list

## index loop
- `loop-list-indexes`: Loop over the indexes of a list
- `std-parallel-range`: Compute f(i) for a range of indices in parallel

## index()
- `list-index-of`: Find the position of a value in a list

## indexes
- `loop-list-indexes`: Loop over the indexes of a list

## indexof
- `list-contains`: Check whether a list contains a value
- `list-index-of`: Find the position of a value in a list
- `list-remove-value`: Remove a value from a list
- `text-between`: Extract the text between two markers
- `text-contains`: Check whether a string contains another
- `text-indexof`: Find the position of a substring
- `text-replace-first`: Replace only the first occurrence

## indexof loop
- `text-count-occurrences`: Count how many times a substring occurs

## indexoutofbounds
- `error-runtime-errors`: Catch built-in run-time errors (index, division by zero)

## indices
- `loop-list-indexes`: Loop over the indexes of a list
- `loop-with-index`: Loop over a list with the index of each element

## indirect enum
- `enum-recursive`: Build a recursive data type (an expression tree)

## inference
- `generic-explicit-type`: Give a generic function's type argument explicitly

## infinity
- `num-division-by-zero`: Divide without crashing when the divisor is zero
- `std-math-isfinite`: Reject infinite and NaN results with isFinite

## information hiding
- `class-private-field`: Make a field private

## inheritance
- `class-inheritance`: Extend a base class and call its constructor
- `iface-with-base-class`: Extend a class and implement an interface at the same time

## ini
- `text-key-value`: Split "key=value" text at the first separator

## init
Language keyword (declaration, Editors/Language/froglet-language.json).
- `class-constructor`: Declare a class with a constructor

## initialize list
- `list-fill-n`: Create a list holding n copies of a value

## initializer
- `class-field-defaults`: Give class fields default values

## inject
- `list-fold`: Combine all elements into one value (fold, reduce)

## inner function
- `fn-local-function`: Declare a helper function inside another function

## inner map
- `map-nested`: Add a value to a nested map

## insert
- `list-insert-at`: Insert an element at a position in a list

## insert(index, value)
- `list-insert-at`: Insert an element at a position in a list

## insertion order
- `map-set-update`: Replace the value of an existing key
- `map-sorted-keys`: Iterate over a map in key order

## instance
- `class-constructor`: Declare a class with a constructor

## instanceof
- `class-type-test`: Check an object's class at run time (is, as?, match)
- `iface-type-test`: Check whether a value implements an interface
- `null-safe-cast`: Cast a value only when it has the right type
- `print-type`: Print the type of a value

## int times float
- `num-int-float-mix`: Multiply an Int by a Float

## int to float
- `num-int-to-float`: Store a whole number as a Float

## int to string
- `text-number-to-string`: Convert a number to a string

## int()
- `num-round-to-int`: Round a Float to the nearest integer
- `text-parse-int`: Parse an integer from a string

## int.max_value
- `num-overflow`: Detect integer overflow

## int.parse
- `text-parse-int`: Parse an integer from a string

## int.tryparse
- `text-parse-int-safely`: Parse a number that may be invalid (toIntOrNull)

## int8
- `num-byte-overflow`: Add to a Byte (UInt8) past 255

## integer division
- `list-average`: Compute the average of a list of integers
- `num-average`: Compute the average of a list of integers
- `num-divmod`: Split a quantity into quotient and remainder (minutes and seconds)
- `num-float-list`: Make a list of Floats from whole numbers
- `num-percent`: Compute a percentage with integers
- `recipe-temperature-table`: Print a conversion table with a stepped loop
- `std-math-ceil`: Round up with ceil, for the number of pages

## integer power
- `num-int-power`: Raise an integer to a power

## integer.parseint
- `text-parse-int`: Parse an integer from a string

## interface
Language keyword (declaration, Editors/Language/froglet-language.json).
- `iface-implement`: Declare an interface and implement it in a class

## interface body
- `iface-default-method`: Share a method body between implementations (no default methods)

## interface check
- `iface-type-test`: Check whether a value implements an interface

## interface inheritance
- `iface-extends`: Make one interface extend another

## interface property
- `iface-property`: Require a property in an interface

## interleave
- `std-streams-merge`: Merge several streams into one as items arrive

## interpolation
- `loop-for-each`: Loop over the elements of a list
- `text-interpolate`: Insert variables into a string (string interpolation)
- `text-interpolate-expression`: Put an expression inside a string template

## intersect
- `set-union-intersection`: Compute the union and intersection of two sets

## intersection
- `set-union-intersection`: Compute the union and intersection of two sets

## intrange.sum
- `loop-sum-range`: Sum the integers from 1 to n

## intstream.range
- `num-range-list`: Make a list of numbers from A to B by a step

## invalid float
- `num-nan`: Check whether a Float is NaN

## invalid number
- `text-parse-int-safely`: Parse a number that may be invalid (toIntOrNull)

## invalid result
- `std-math-isnan`: Check whether a computation gave NaN

## inventory
- `recipe-inventory`: Keep an inventory with stock that cannot go below zero

## inverse
- `map-invert`: Invert a map (swap keys and values)

## invert
- `map-invert`: Invert a map (swap keys and values)

## invert order
- `list-reverse`: Reverse a list

## invokeall
- `async-pool-together`: Run two independent computations at the same time
- `std-parallel-all`: Run a few different tasks at once and get every result

## is
Language keyword (control, Editors/Language/froglet-language.json).
- `class-type-test`: Check an object's class at run time (is, as?, match)
- `iface-type-test`: Check whether a value implements an interface
- `null-safe-cast`: Cast a value only when it has the right type

## isblank
- `text-is-blank`: Check whether a string is empty or only spaces

## isclose
- `num-float-compare`: Compare two Floats for equality

## isdesktop
- `std-platform-form`: Adapt a layout to a phone, a tablet or a desktop

## isempty
- `list-is-empty`: Create an empty list and test whether it is empty
- `map-is-empty`: Check whether a map is empty
- `text-is-blank`: Check whether a string is empty or only spaces

## iseven
- `num-even-odd`: Check whether a number is even or odd

## isfinite
- `std-math-isfinite`: Reject infinite and NaN results with isFinite

## isinstance
- `class-type-test`: Check an object's class at run time (is, as?, match)

## ismobile
- `std-platform-form`: Adapt a layout to a phone, a tablet or a desktop

## isnan
- `num-nan`: Check whether a Float is NaN
- `std-math-isnan`: Check whether a computation gave NaN

## isnative
- `std-platform-target`: Choose code for the web build or the native build

## isnullorempty
- `null-vs-empty`: Tell an absent value from an empty string
- `text-null-or-empty`: Check a nullable string for null or empty

## isnullorwhitespace
- `text-is-blank`: Check whether a string is empty or only spaces

## isodd
- `num-even-odd`: Check whether a number is even or odd

## isok
- `error-match-result`: Get the value out of a Result

## ispresent
- `null-optional-type`: Use Optional instead of a nullable type

## isrunning
- `std-actors-status`: Check whether an actor runs and how often it restarted

## istablet
- `std-platform-form`: Adapt a layout to a phone, a tablet or a desktop

## isweb
- `std-platform-target`: Choose code for the web build or the native build

## items()
- `map-iterate`: Iterate over a map's keys and values
- `print-map-entries`: Print each key and value of a map

## iterate
- `loop-for-each`: Loop over the elements of a list

## iterate characters
- `text-walk-characters`: Loop over the characters of a string

## iterate enum
- `enum-all-values`: List every value of an enum

## iterate map
- `map-iterate`: Iterate over a map's keys and values
- `print-map-entries`: Print each key and value of a map

## iterate until
- `loop-while`: Repeat while a condition holds

## iteration order
- `map-sorted-keys`: Iterate over a map in key order

## iterator protocol
- `std-sync-channel-next`: Read a channel step by step with next() and Received

## iterator.remove
- `loop-remove-while-looping`: Remove elements of a list while walking it

## iteratorresult
- `std-sync-channel-next`: Read a channel step by step with next() and Received

## itertools.accumulate
- `recipe-running-total`: Compute running totals and a moving average of a list

## itertools.chain
- `list-flatten`: Flatten a list of lists

## itertools.combinations
- `loop-all-pairs`: Loop over every pair of elements once

## itoa
- `text-number-to-string`: Convert a number to a string

## job.cancel
- `async-cancel-timer`: Cancel a pending sleep so it never completes
- `std-streams-cancel`: Stop reading a stream so its producer stops

## join
- `async-future-all`: Run several async calls at once and wait for all of them
- `std-parallel-all`: Run a few different tasks at once and get every result
- `std-workers-join-blocking`: Wait for a worker from top-level code
- `std-workers-spawn-join`: Run a function on another thread and wait for its result
- `text-build-in-loop`: Build a string piece by piece in a loop (StringBuilder)
- `text-concatenate`: Concatenate strings
- `text-join`: Join a list of strings with a separator

## join numbers
- `list-join-numbers`: Join a list of numbers into a string
- `text-join-numbers`: Join a list of numbers into a string

## joinblocking
- `std-workers-join-blocking`: Wait for a worker from top-level code

## jointostring
- `list-join-numbers`: Join a list of numbers into a string
- `text-join`: Join a list of strings with a separator
- `text-join-numbers`: Join a list of numbers into a string

## keep
- `list-filter`: Keep the elements that match a condition (filter)
- `std-streams-filter`: Keep only some items of a stream with filter

## keep original
- `list-sort-copy`: Sort a copy without changing the original

## key exists
- `map-contains-key`: Check whether a map has a key

## key function
- `record-sort-list`: Sort a list of records by a field

## key order
- `set-sorted-map`: Keep a map sorted by key

## key value
- `print-map-entries`: Print each key and value of a map
- `text-key-value`: Split "key=value" text at the first separator

## key=lambda
- `list-sort-by-field`: Sort a list of records by a field

## key=len
- `text-sort-by-length`: Sort strings by length

## key=str.lower
- `text-sort-ignore-case`: Sort strings alphabetically, ignoring case

## keyerror
- `error-runtime-errors`: Catch built-in run-time errors (index, division by zero)
- `map-get-missing`: Read a key that may be missing

## keys
- `map-keys-values-list`: Get the keys and the values of a map as lists

## keys and values
- `map-iterate`: Iterate over a map's keys and values

## keys()
- `map-keys-values-list`: Get the keys and the values of a map as lists

## keyset
- `map-keys-values-list`: Get the keys and the values of a map as lists

## keyword arguments
- `class-init-defaults`: Give constructor parameters default values and pass them by name
- `fn-named-args`: Pass arguments by name

## kwargs
- `class-init-defaults`: Give constructor parameters default values and pass them by name
- `fn-named-args`: Pass arguments by name

## labeled break
- `loop-nested-exit`: Leave two nested loops at once

## labelled arguments
- `fn-named-args`: Pass arguments by name

## lambda
- `fn-lambda`: Write a lambda (anonymous function)

## lambda in loop
- `fn-loop-capture`: Capture a loop variable in a lambda

## lambda parameter
- `fn-function-type`: Take a function as a parameter

## lambda property
- `class-function-field`: Store a function in a field and call it

## largest
- `list-min-max`: Find the smallest and largest value of a list
- `num-min-max`: Find the smallest and largest value (of a list too)

## largest field
- `list-max-by`: Find the element with the largest field

## largest first
- `list-sort-descending`: Sort a list in descending order

## largest value
- `map-max-value`: Find the key with the largest value

## last
- `list-stack-pop`: Use a list as a stack (push, peek, pop)

## last character
- `text-char-at`: Get the character at an index

## last dot
- `text-file-extension`: Get a file's extension (the text after the last dot)

## last element
- `list-negative-index`: Read and write the last element of a list

## last expression
- `fn-void`: Write a function that returns nothing

## last n
- `list-last-n`: Take the last n elements of a list
- `set-deque-window`: Keep only the last n values (a sliding window)

## last n characters
- `text-last-n`: Take the last N characters of a string

## last occurrence
- `text-last-index-of`: Find the last occurrence of a substring

## last()
- `list-negative-index`: Read and write the last element of a list

## lastindex
- `loop-list-indexes`: Loop over the indexes of a list
- `text-last-index-of`: Find the last occurrence of a substring

## lastindexof
- `list-index-of`: Find the position of a value in a list
- `text-file-extension`: Get a file's extension (the text after the last dot)
- `text-last-index-of`: Find the last occurrence of a substring

## late binding
- `fn-loop-capture`: Capture a loop variable in a lambda

## launch
- `async-detach`: Start an async task in the background and carry on

## leading spaces
- `text-trim-start`: Trim only the start (left side) of a string

## leading zeros
- `text-zero-pad-number`: Format a number with leading zeros

## leave loop
- `loop-break`: Stop a loop at the first match

## left
- `text-first-n`: Take the first N characters of a string, even a short one

## left pad
- `text-pad-left`: Pad a string on the left to a width (padStart)

## left trim
- `text-trim-start`: Trim only the start (left side) of a string

## len
- `list-is-empty`: Create an empty list and test whether it is empty
- `map-is-empty`: Check whether a map is empty
- `text-length`: Get the length of a string

## length
- `list-is-empty`: Create an empty list and test whether it is empty
- `map-is-empty`: Check whether a map is empty
- `text-length`: Get the length of a string

## length()
- `text-length`: Get the length of a string

## lens
- `record-nested`: Update a field inside a nested record

## less than
- `text-compare-order`: Compare two strings alphabetically (compareTo)

## let
- `class-readonly-field`: Make a field read-only after construction

## let it crash
- `std-actors-supervisor`: Restart an actor that fails with a Supervisor

## letter grade
- `recipe-grade-book`: Average students' grades and assign letter grades

## letters
- `loop-string-chars`: Loop over the characters of a string

## lifecycle
- `std-actors-supervisor-events`: Listen to what a Supervisor does

## lifo
- `list-stack-pop`: Use a list as a stack (push, peek, pop)

## limit
- `list-take-first-n`: Take the first n elements, even when the list is shorter
- `num-clamp`: Clamp a value between a minimum and a maximum
- `std-streams-take`: Take the first few matching items of a stream

## line break
- `print-empty-line`: Print an empty line
- `text-multiline`: Write a multi-line string

## linear algebra
- `recipe-matrix`: Multiply two matrices stored as lists of lists

## link
- `std-actors-exited`: Catch the error of an actor nobody supervises

## linked actors
- `std-actors-one-for-all`: Restart every actor of a group when one fails

## list
- `list-create-typed`: Create a list with an element type and add to it

## list comprehension
- `list-filter`: Keep the elements that match a condition (filter)
- `list-map`: Transform every element into a new list (map)

## list field
- `class-list-field`: Keep a list inside an object and hand out a copy
- `record-list-field`: Compare records that hold lists

## list of doubles
- `num-float-list`: Make a list of Floats from whole numbers

## list of functions
- `fn-list-of-functions`: Keep functions in a list and run them in order

## list of interface
- `iface-list`: Keep objects of different classes in one list

## list of keys
- `map-keys-values-list`: Get the keys and the values of a map as lists

## list of lists
- `list-grid-create`: Create a two-dimensional grid (list of lists)

## list of numbers
- `num-range-list`: Make a list of numbers from A to B by a step

## list to string
- `text-join-numbers`: Join a list of numbers into a string

## list(xs)
- `list-copy`: Copy a list instead of sharing it

## list.filled
- `list-fill-n`: Create a list holding n copies of a value

## list.insert
- `list-insert-at`: Insert an element at a position in a list

## list.remove(x)
- `list-remove-value`: Remove a value from a list

## list.sort()
- `list-sort-in-place`: Sort a list of numbers

## list<any>
- `iface-list`: Keep objects of different classes in one list

## list<float>
- `num-float-list`: Make a list of Floats from whole numbers

## list<t>
- `list-create-typed`: Create a list with an element type and add to it

## literal
- `list-create-typed`: Create a list with an element type and add to it

## literal pattern
- `enum-match-literal`: Match on specific payload values

## ljust
- `print-table-row`: Print aligned table rows
- `recipe-aligned-report`: Print a text report with aligned columns

## ln
- `std-math-log`: Take a natural logarithm, for a growth rate

## load shedding
- `std-sync-channel-trysend`: Offer a value to a full channel without waiting

## local function
- `fn-local-function`: Declare a helper function inside another function

## localecompare
- `list-sort-strings-ignore-case`: Sort strings alphabetically, ignoring case
- `text-compare-order`: Compare two strings alphabetically (compareTo)
- `text-sort-ignore-case`: Sort strings alphabetically, ignoring case

## locate
- `text-indexof`: Find the position of a substring

## lockstep
- `loop-two-lists`: Loop over two lists together

## lodash debounce
- `std-streams-debounce`: Keep only the last item of each burst with debounce

## lodash throttle
- `std-streams-throttle`: Let at most one item through per interval with throttle

## log
- `std-math-log`: Take a natural logarithm, for a growth rate

## log and rethrow
- `error-rethrow`: Log an error and let it continue upwards

## log10
- `std-math-log10`: Count the digits of a number with a base-10 logarithm

## logarithm base 10
- `std-math-log10`: Count the digits of a number with a base-10 logarithm

## logging
- `std-actors-supervisor-events`: Listen to what a Supervisor does

## long
- `num-overflow`: Detect integer overflow

## lookup
- `set-membership`: Check membership quickly with a set built from a list
- `std-actors-lookup`: Find a running actor by its name

## lookup table
- `fn-map-of-functions`: Pick a function by name from a map (dispatch table)

## loop
- `num-digit-sum`: Sum the digits of an integer

## loop list
- `loop-for-each`: Loop over the elements of a list

## loop string
- `text-walk-characters`: Loop over the characters of a string

## loop until
- `loop-while`: Repeat while a condition holds

## low memory warning
- `std-memory-pressure`: Drop a cache when the program is under memory pressure

## lower
- `text-upper-lower`: Convert a string to upper or lower case

## lower_bound
- `set-sorted-set`: Keep values sorted and find the nearest one

## lowercase
- `list-sort-strings-ignore-case`: Sort strings alphabetically, ignoring case
- `text-upper-lower`: Convert a string to upper or lower case

## lru_cache
- `fn-recursion`: Write a recursive function (and memoize it)

## lstrip
- `text-remove-prefix`: Remove a prefix from a string
- `text-trim-start`: Trim only the start (left side) of a string

## ltrim
- `text-trim-start`: Trim only the start (left side) of a string

## magnitude
- `num-abs`: Get the absolute value of an integer
- `std-math-hypot`: Measure the length of a vector without overflow

## mailbox
- `std-actors-spawn-send`: Start an actor and send it messages

## mailbox full
- `std-actors-trysend`: Offer a message to an actor without waiting

## main
- `async-entry-point`: Start async code from the top level of a file

## manual loop
- `std-sync-channel-next`: Read a channel step by step with next() and Received

## map
- `list-map`: Transform every element into a new list (map)
- `recipe-inventory`: Keep an inventory with stock that cannot go below zero
- `recipe-vote-tally`: Tally votes and find the winner, ties included
- `recipe-word-frequency`: Count how often each word appears in a text
- `std-parallel-map`: Apply a function to every element on several threads
- `std-streams-map`: Transform every item of a stream with map

## map entries
- `map-transform-values`: Build a new map with transformed values

## map field
- `class-map-field`: Count things in a map held by an object

## map in place
- `list-update-in-place`: Change every element of a list in place

## map key
- `record-map-key`: Use a record as a map key

## map literal
- `map-create-literal`: Create a map literal whose key comes from a variable

## map of lists
- `recipe-grade-book`: Average students' grades and assign letter grades

## map of maps
- `map-nested`: Add a value to a nested map

## map str
- `text-join-numbers`: Join a list of numbers into a string

## map to string
- `list-join-numbers`: Join a list of numbers into a string

## map()
- `list-map`: Transform every element into a new list (map)

## map.remove
- `map-remove`: Remove a key and use its value

## mapasync
- `std-streams-map-async`: Call an async function on each item, a few at a time

## mapasync akka
- `std-streams-map-async`: Call an async function on each item, a few at a time

## mapblocking
- `std-parallel-map-blocking`: Run a parallel map from top-level code

## mapof
- `map-create-literal`: Create a map literal whose key comes from a variable

## mapresults
- `std-parallel-map-results`: Keep going when some elements fail, with mapResults

## mapvalues
- `map-transform-values`: Build a new map with transformed values

## markers
- `text-between`: Extract the text between two markers

## match
- `enum-match`: Handle every case of an enum with match
- `recipe-state-machine`: Write a small state machine with an enum and match
- `record-match`: Match on the fields of a record
- `text-match-string`: Switch on a string value

## match against variable
- `enum-match-variable`: Compare a payload with a variable in a match

## match block
- `enum-match-block`: Run several statements in a match arm

## match expression
- `enum-match-block`: Run several statements in a match arm

## match order
- `enum-match-literal`: Match on specific payload values

## match result
- `error-match-result`: Get the value out of a Result

## matches
- `text-count-occurrences`: Count how many times a substring occurs

## math.abs
- `num-abs`: Get the absolute value of an integer
- `std-math-abs`: Compare two Floats within a tolerance with abs

## math.addexact
- `num-overflow`: Detect integer overflow

## math.atan2
- `std-math-atan2`: Get the angle of a vector with atan2

## math.ceil
- `std-math-ceil`: Round up with ceil, for the number of pages

## math.clamp
- `num-clamp`: Clamp a value between a minimum and a maximum

## math.cos
- `std-math-sin-cos`: Find a point on a circle with sine and cosine

## math.e
- `std-math-exp`: Compute e to a power, for continuous growth

## math.exp
- `std-math-exp`: Compute e to a power, for continuous growth

## math.floor
- `num-floor-ceil`: Round down (floor) and up (ceil)
- `std-math-floor`: Round down with floor, for the grid cell of a position

## math.floordiv
- `num-floor-division`: Divide negative integers rounding down (floor division)

## math.hypot
- `std-math-hypot`: Measure the length of a vector without overflow

## math.isfinite
- `std-math-isfinite`: Reject infinite and NaN results with isFinite

## math.isnan
- `std-math-isnan`: Check whether a computation gave NaN

## math.log
- `std-math-log`: Take a natural logarithm, for a growth rate

## math.log10
- `std-math-log10`: Count the digits of a number with a base-10 logarithm

## math.max
- `list-min-max`: Find the smallest and largest value of a list
- `num-min-max`: Find the smallest and largest value (of a list too)

## math.pi
- `std-math-pi`: Use the constant pi for the area and circumference of a circle

## math.pow
- `num-int-power`: Raise an integer to a power
- `std-math-pow`: Raise a number to a power, for compound interest

## math.round
- `num-round-half`: Round halves (2.5, -2.5) the way you expect
- `num-round-to-decimals`: Round a Float to 2 decimal places, as a number
- `num-round-to-int`: Round a Float to the nearest integer
- `std-math-round`: Round a Float to the nearest Int

## math.sin
- `std-math-sin-cos`: Find a point on a circle with sine and cosine

## math.sqrt
- `num-square-root`: Compute a square root or a distance
- `std-math-sqrt`: Compute a square root, for the distance between two points

## math.tan
- `std-math-tan`: Use the tangent of an angle, for the height of a tree

## matrix
- `list-grid-create`: Create a two-dimensional grid (list of lists)
- `loop-nested-grid`: Loop over the rows and cells of a grid
- `print-nested-list`: Print a nested list as a grid

## matrix multiplication
- `recipe-matrix`: Multiply two matrices stored as lists of lists

## max
- `generic-compare`: Compare values of a generic type
- `list-min-max`: Find the smallest and largest value of a list
- `num-min-max`: Find the smallest and largest value (of a list too)

## max by count
- `recipe-vote-tally`: Tally votes and find the winner, ties included

## max by value
- `map-max-value`: Find the key with the largest value

## max int
- `num-overflow`: Detect integer overflow

## max length
- `text-truncate-ellipsis`: Shorten a string with an ellipsis

## max(d, key=d.get)
- `map-max-value`: Find the key with the largest value

## max(key=)
- `list-max-by`: Find the element with the largest field

## maxby
- `list-max-by`: Find the element with the largest field
- `map-max-value`: Find the key with the largest value

## maxbyornull
- `list-max-by`: Find the element with the largest field
- `map-max-value`: Find the key with the largest value

## maximum
- `list-min-max`: Find the smallest and largest value of a list

## maxlen
- `set-deque-window`: Keep only the last n values (a sliding window)

## maxof
- `num-min-max`: Find the smallest and largest value (of a list too)

## maxornull
- `list-min-max`: Find the smallest and largest value of a list
- `num-min-max`: Find the smallest and largest value (of a list too)

## maxrestarts
- `std-actors-gave-up`: Find out that a Supervisor gave up

## maybe
- `generic-enum`: Declare a generic enum
- `generic-nullable-result`: Return "nothing found" from a generic function
- `null-declare`: Declare a variable that may be absent
- `null-optional-type`: Use Optional instead of a nullable type

## mean
- `list-average`: Compute the average of a list of integers
- `num-average`: Compute the average of a list of integers
- `recipe-statistics`: Compute the mean, median and standard deviation of numbers

## media query
- `std-platform-form`: Adapt a layout to a phone, a tablet or a desktop

## median
- `recipe-statistics`: Compute the mean, median and standard deviation of numbers

## member
- `class-this-required`: Read and change a field inside a method

## member function
- `class-call-own-method`: Call one method from another in the same class

## member variable
- `class-field-defaults`: Give class fields default values

## membership
- `list-contains`: Check whether a list contains a value
- `set-membership`: Check membership quickly with a set built from a list

## memoization
- `fn-recursion`: Write a recursive function (and memoize it)

## memory pressure
- `std-memory-pressure`: Drop a cache when the program is under memory pressure

## merge
- `map-merge`: Merge two maps, the second one winning
- `std-streams-merge`: Merge several streams into one as items arrive

## merge counts
- `map-merge-counts`: Merge two count maps by adding their values

## merge lists
- `list-concat`: Concatenate two lists

## merge with
- `map-merge-counts`: Merge two count maps by adding their values

## mergewith
- `map-merge-counts`: Merge two count maps by adding their values

## message passing
- `std-actors-spawn-send`: Start an actor and send it messages
- `std-sync-channel-receive`: Receive single values from a channel

## method
- `class-this-required`: Read and change a field inside a method
- `fn-declare`: Declare a function with typed parameters and a return type

## method as value
- `fn-method-callback`: Pass an object's method as a callback

## method call
- `class-call-own-method`: Call one method from another in the same class

## method overloading
- `fn-overload`: Overload a function on parameter types

## method reference
- `fn-method-callback`: Pass an object's method as a callback
- `fn-pass-named-function`: Pass a named function as an argument

## middleware
- `fn-list-of-functions`: Keep functions in a list and run them in order

## migration
- `std-store-change`: Migrate a store field when a reload changes its type

## min
- `list-min-max`: Find the smallest and largest value of a list
- `num-min-max`: Find the smallest and largest value (of a list too)

## min-heap
- `recipe-task-priority`: Process tasks in order of priority
- `set-priority-queue`: Take items in priority order (priority queue)

## minby
- `list-max-by`: Find the element with the largest field

## minimum
- `list-min-max`: Find the smallest and largest value of a list

## minof
- `num-min-max`: Find the smallest and largest value (of a list too)

## minornull
- `list-min-max`: Find the smallest and largest value of a list

## minus
- `set-difference`: Remove from a set the values another set holds

## minutes seconds
- `num-divmod`: Split a quantity into quotient and remainder (minutes and seconds)

## mirror
- `text-palindrome`: Check whether a word is a palindrome

## missing key
- `map-get-missing`: Read a key that may be missing
- `map-get-nullable`: Tell a missing key from a stored default value

## missing value
- `record-optional-field`: Give a record an optional field

## mixed arithmetic
- `num-int-float-mix`: Multiply an Int by a Float

## mixin
- `iface-default-method`: Share a method body between implementations (no default methods)

## mixins
- `iface-several`: Implement several interfaces in one class

## mod
- `num-modulo-negative`: Wrap a negative number into a range (positive modulo)

## modify each
- `list-update-in-place`: Change every element of a list in place

## modify while iterating
- `map-update-all`: Change every value of a map

## module alias
- `module-include-alias`: Use a standard module under a short name

## modulo
- `num-divmod`: Split a quantity into quotient and remainder (minutes and seconds)
- `num-modulo-negative`: Wrap a negative number into a range (positive modulo)

## modulo 2
- `num-even-odd`: Check whether a number is even or odd

## monadic bind
- `error-question-mark`: Pass an error up to the caller with ?

## money
- `num-money-cents`: Add money amounts without Float errors
- `recipe-bank-account`: Model a bank account that refuses overdrafts

## monitor
- `std-actors-exited`: Catch the error of an actor nobody supervises
- `std-actors-supervisor-events`: Listen to what a Supervisor does

## moving average
- `recipe-running-total`: Compute running totals and a moving average of a list

## mpsc
- `std-workers-channel`: Send values from a worker thread over a WorkerChannel

## multi-line arm
- `enum-match-block`: Run several statements in a match arm

## multi-line string
- `text-multiline`: Write a multi-line string

## multiple catch
- `error-typed-catch`: Catch different error types differently

## multiple dispatch
- `fn-overload`: Overload a function on parameter types

## multiple inheritance
- `iface-several`: Implement several interfaces in one class

## multiple interfaces
- `iface-several`: Implement several interfaces in one class

## multiple return values
- `record-return-several`: Return several values from a function

## multiple values
- `print-several-values`: Print several values on one line

## multiply string
- `text-repeat`: Repeat a string N times

## multiprocessing
- `std-workers-spawn-join`: Run a function on another thread and wait for its result

## multiprocessing.pool.map
- `std-parallel-map`: Apply a function to every element on several threads

## mutablelistof
- `list-create-typed`: Create a list with an element type and add to it

## mutablesetof
- `set-create-add`: Create a set and add values to it

## mutate argument
- `class-pass-to-function`: Change an object inside a function

## mutate field
- `class-this-required`: Read and change a field inside a method

## mutate list
- `list-update-in-place`: Change every element of a list in place

## mutate map
- `map-update-all`: Change every value of a map

## n copies
- `list-fill-n`: Create a list holding n copies of a value

## name()
- `enum-text`: Turn an enum into text and back
- `print-enum`: Print an enum value with its type name

## named arguments
- `class-init-defaults`: Give constructor parameters default values and pass them by name
- `fn-named-args`: Pass arguments by name

## named constructor
- `class-named-constructor`: Add a second, named constructor

## named fields
- `record-declare`: Declare a record (an immutable data type)

## named import
- `module-import-names`: Import a few names from a module

## namespace
- `module-include-alias`: Use a standard module under a short name

## namespace hygiene
- `module-exclude-std`: Use only the standard-library names you list

## nan
- `num-nan`: Check whether a Float is NaN
- `std-math-isfinite`: Reject infinite and NaN results with isFinite
- `std-math-isnan`: Check whether a computation gave NaN

## narrowing
- `null-check`: Check for null before using a value

## natural logarithm
- `std-math-log`: Take a natural logarithm, for a growth rate

## nearest
- `set-sorted-set`: Keep values sorted and find the nearest one

## nearest integer
- `num-round-to-int`: Round a Float to the nearest integer
- `std-math-round`: Round a Float to the nearest Int

## negative
- `num-abs`: Get the absolute value of an integer
- `num-modulo-negative`: Wrap a negative number into a range (positive modulo)

## negative division
- `num-floor-division`: Divide negative integers rounding down (floor division)

## negative index
- `list-negative-index`: Read and write the last element of a list

## negative numbers
- `std-math-floor`: Round down with floor, for the grid cell of a position

## negative slice
- `list-last-n`: Take the last n elements of a list

## negative step
- `loop-backwards`: Count down from 5 to 1

## nested copy
- `list-deep-copy`: Copy a list of lists so the inner lists are not shared
- `record-nested`: Update a field inside a nested record

## nested function
- `fn-local-function`: Declare a helper function inside another function

## nested list
- `list-flatten`: Flatten a list of lists
- `list-grid-create`: Create a two-dimensional grid (list of lists)
- `print-nested-list`: Print a nested list as a grid
- `recipe-matrix`: Multiply two matrices stored as lists of lists

## nested lookup
- `null-safe-chain`: Chain lookups that may each be missing

## nested loop
- `loop-all-pairs`: Loop over every pair of elements once
- `loop-nested-grid`: Loop over the rows and cells of a grid

## nested loops
- `loop-nested-exit`: Leave two nested loops at once

## nested map
- `map-nested`: Add a value to a nested map

## nested pattern
- `enum-nested-pattern`: Match a record inside an enum payload

## nested record
- `record-nested`: Update a field inside a nested record

## new
- `class-constructor`: Declare a class with a constructor

## new map
- `map-transform-values`: Build a new map with transformed values

## new promise
- `async-future-from`: Wrap a callback API in a Future

## newline
- `print-empty-line`: Print an empty line
- `text-escapes`: Put quotes, tabs, backslashes or a dollar sign in a string
- `text-multiline`: Write a multi-line string

## next
- `loop-continue`: Skip some passes of a loop
- `std-sync-channel-next`: Read a channel step by step with next() and Received

## next()
- `list-find-first`: Find the first element that matches a condition

## no duplicates
- `set-create-add`: Create a set and add values to it

## no entries
- `map-is-empty`: Check whether a map is empty

## no line break
- `print-same-line`: Print in a loop without a line break each time

## no prelude
- `module-exclude-std`: Use only the standard-library names you list

## no return value
- `fn-void`: Write a function that returns nothing

## nominal typing
- `iface-implement`: Declare an interface and implement it in a class

## non-blocking
- `std-actors-trysend`: Offer a message to an actor without waiting
- `std-sync-semaphore-tryacquire`: Take a permit only if one is free right now

## non-blocking send
- `std-sync-channel-trysend`: Offer a value to a full channel without waiting

## non-null
- `null-filter-list`: Remove the nulls from a list

## non-null assertion
- `null-require`: Turn a nullable value into a non-null one, or fail

## none
- `fn-void`: Write a function that returns nothing
- `null-declare`: Declare a variable that may be absent
- `null-return-none`: Return null when a function has no result
- `print-null`: Print a value that may be null

## none default
- `fn-default-params`: Give a parameter a default value

## none vs empty
- `null-vs-empty`: Tell an absent value from an empty string

## nonlocal
- `fn-closure-counter`: Keep state in a closure

## norm
- `std-math-hypot`: Measure the length of a vector without overflow

## not a number
- `num-nan`: Check whether a Float is NaN
- `std-math-isnan`: Check whether a computation gave NaN

## not found
- `null-return-none`: Return null when a function has no result

## now
- `async-sleep`: Wait for a while inside an async function

## null
Language keyword (literals, Editors/Language/froglet-language.json).
- `class-nullable-field`: Declare a field that may be null
- `map-get-nullable`: Tell a missing key from a stored default value
- `null-declare`: Declare a variable that may be absent
- `record-optional-field`: Give a record an optional field
- `std-sync-semaphore-tryacquire`: Take a permit only if one is free right now

## null check
- `error-throw-expression`: Fail when a value is missing
- `null-check`: Check for null before using a value
- `text-null-or-empty`: Check a nullable string for null or empty

## null coalescing
- `null-default`: Use a default value when a value is null
- `text-default-if-null`: Use a default when a string is null

## null collection
- `null-optional-loop`: Loop over a list that may be null

## null or empty
- `text-null-or-empty`: Check a nullable string for null or empty

## null propagation
- `null-safe-chain`: Chain lookups that may each be missing

## null result
- `generic-nullable-result`: Return "nothing found" from a generic function

## null safety
- `class-nullable-field`: Declare a field that may be null
- `print-null`: Print a value that may be null

## null text
- `null-print`: Print a value that may be null

## null vs empty
- `null-vs-empty`: Tell an absent value from an empty string

## nullable
- `class-nullable-field`: Declare a field that may be null
- `map-get-nullable`: Tell a missing key from a stored default value
- `null-declare`: Declare a variable that may be absent
- `null-typed-safe-call`: Call a method on a value read with get
- `print-null`: Print a value that may be null

## nullable elements
- `null-filter-list`: Remove the nulls from a list

## nullable field
- `record-optional-field`: Give a record an optional field

## nullable list
- `null-optional-loop`: Loop over a list that may be null

## nullable print
- `null-print`: Print a value that may be null

## nullable return
- `generic-nullable-result`: Return "nothing found" from a generic function
- `null-return-none`: Return null when a function has no result

## nullable string
- `text-null-or-empty`: Check a nullable string for null or empty

## number of digits
- `std-math-log10`: Count the digits of a number with a base-10 logarithm

## number to digits
- `num-digit-sum`: Sum the digits of an integer

## number to string
- `text-number-to-string`: Convert a number to a string

## number.isfinite
- `std-math-isfinite`: Reject infinite and NaN results with isFinite

## numberformat
- `text-thousands-separator`: Format a number with thousands separators

## numberformatexception
- `text-parse-int-safely`: Parse a number that may be invalid (toIntOrNull)

## numpy
- `recipe-statistics`: Compute the mean, median and standard deviation of numbers

## numpy dot
- `recipe-matrix`: Multiply two matrices stored as lists of lists

## object
- `class-constructor`: Declare a class with a constructor

## object identity
- `class-copy-object`: Copy an object instead of sharing it

## object literal
- `map-create-literal`: Create a map literal whose key comes from a variable

## object reference
- `class-pass-to-function`: Change an object inside a function

## object.assign
- `map-merge`: Merge two maps, the second one winning

## object.entries
- `map-iterate`: Iterate over a map's keys and values

## object.fromentries
- `map-transform-values`: Build a new map with transformed values

## object.keys
- `map-keys-values-list`: Get the keys and the values of a map as lists

## object.values
- `map-keys-values-list`: Get the keys and the values of a map as lists

## observable.filter
- `std-streams-filter`: Keep only some items of a stream with filter

## observable.map
- `std-streams-map`: Transform every item of a stream with map

## observable.merge
- `std-streams-merge`: Merge several streams into one as items arrive

## observable.take
- `std-streams-take`: Take the first few matching items of a stream

## odd
- `num-even-odd`: Check whether a number is even or odd

## odd numbers
- `loop-continue`: Skip some passes of a loop

## offer
- `set-deque-queue`: Use a first-in, first-out queue
- `std-actors-trysend`: Offer a message to an actor without waiting
- `std-sync-channel-trysend`: Offer a value to a full channel without waiting

## ok
- `async-then`: React to a Future's result with then
- `error-result`: Return a success or an error value (Result)
- `recipe-bank-account`: Model a bank account that refuses overdrafts
- `recipe-inventory`: Keep an inventory with stock that cannot go below zero
- `std-parallel-map-results`: Keep going when some elements fail, with mapResults

## on
Language keyword (declaration, Editors/Language/froglet-language.json).
Examples that write it (text match): `std-platform-target`, `record-match`, `std-parallel-pool`.

## on:
- `std-parallel-pool`: Run parallel calls on a dedicated pool of workers

## one_for_all
- `std-actors-one-for-all`: Restart every actor of a group when one fails

## one_for_one
- `std-actors-supervisor`: Restart an actor that fails with a Supervisor

## oneforall
- `std-actors-one-for-all`: Restart every actor of a group when one fails

## oneforone
- `std-actors-one-for-all`: Restart every actor of a group when one fails

## onevent
- `std-actors-supervisor-events`: Listen to what a Supervisor does

## onreload
- `std-store-change`: Migrate a store field when a reload changes its type

## onremoved
- `std-store-policy`: Choose what a reload does with removed or retyped fields

## onretyped
- `std-store-policy`: Choose what a reload does with removed or retyped fields

## ontrimmemory
- `std-memory-pressure`: Drop a cache when the program is under memory pressure

## open class
- `class-inheritance`: Extend a base class and call its constructor

## openmp parallel for
- `async-pool-for`: Run a loop's iterations on a pool of workers

## operating system
- `std-platform-name`: Find out which operating system the program runs on

## option
- `class-nullable-field`: Declare a field that may be null
- `error-result`: Return a success or an error value (Result)
- `null-optional-type`: Use Optional instead of a nullable type
- `record-optional-field`: Give a record an optional field

## option<t>
- `generic-enum`: Declare a generic enum
- `generic-nullable-result`: Return "nothing found" from a generic function

## optional
- `class-nullable-field`: Declare a field that may be null
- `generic-nullable-result`: Return "nothing found" from a generic function
- `map-get-nullable`: Tell a missing key from a stored default value
- `null-declare`: Declare a variable that may be absent
- `null-optional-type`: Use Optional instead of a nullable type
- `print-null`: Print a value that may be null
- `text-null-or-empty`: Check a nullable string for null or empty

## optional argument
- `fn-default-params`: Give a parameter a default value

## optional chaining
- `null-safe-chain`: Chain lookups that may each be missing
- `null-typed-safe-call`: Call a method on a value read with get

## optional field
- `record-optional-field`: Give a record an optional field

## optional iteration
- `null-optional-loop`: Loop over a list that may be null

## optional parameter
- `fn-default-params`: Give a parameter a default value

## optional parameters
- `class-init-defaults`: Give constructor parameters default values and pass them by name

## optional return
- `null-return-none`: Return null when a function has no result

## options
- `recipe-command-line`: Parse a small command line of flags and options

## or else
- `null-default`: Use a default value when a value is null
- `text-default-if-null`: Use a default when a string is null

## ord
- `text-char-code`: Get a character's code and turn a code back into a character

## order
- `list-sort-in-place`: Sort a list of numbers
- `map-sorted-keys`: Iterate over a map in key order
- `text-sort`: Sort a list of strings

## order by
- `map-sort-by-value`: Sort a map's entries by value
- `record-sort-list`: Sort a list of records by a field

## ordered map
- `set-sorted-map`: Keep a map sorted by key

## ordered set
- `set-sorted-set`: Keep values sorted and find the nearest one

## ordereddict
- `set-sorted-map`: Keep a map sorted by key

## ordering
- `text-compare-order`: Compare two strings alphabetically (compareTo)

## orelse
- `null-default`: Use a default value when a value is null
- `null-optional-type`: Use Optional instead of a nullable type

## orelsethrow
- `error-result-to-throw`: Turn a Result into a thrown error
- `error-throw-expression`: Fail when a value is missing

## orempty
- `null-optional-loop`: Loop over a list that may be null

## os name
- `std-platform-name`: Find out which operating system the program runs on

## otp
- `std-actors-gave-up`: Find out that a Supervisor gave up
- `std-actors-one-for-all`: Restart every actor of a group when one fails
- `std-actors-supervisor`: Restart an actor that fails with a Supervisor

## out of range
- `list-safe-index`: Read an index that may be out of range

## out parameter
- `record-return-several`: Return several values from a function

## output format
- `print-values`: See what print shows for each kind of value

## overdraft
- `recipe-bank-account`: Model a bank account that refuses overdrafts

## overflow
- `num-byte-overflow`: Add to a Byte (UInt8) past 255
- `num-overflow`: Detect integer overflow
- `std-math-hypot`: Measure the length of a vector without overflow
- `std-math-isfinite`: Reject infinite and NaN results with isFinite

## overload
- `fn-default-params`: Give a parameter a default value
- `fn-overload`: Overload a function on parameter types

## overloading
- `fn-overload`: Overload a function on parameter types

## override
Language keyword (declaration, Editors/Language/froglet-language.json).
- `class-override`: Override a method in a subclass

## overwrite
- `map-set-update`: Replace the value of an existing key

## padding
- `recipe-aligned-report`: Print a text report with aligned columns

## padend
- `print-table-row`: Print aligned table rows
- `recipe-aligned-report`: Print a text report with aligned columns

## padleft
- `text-pad-left`: Pad a string on the left to a width (padStart)

## padstart
- `recipe-aligned-report`: Print a text report with aligned columns
- `text-pad-left`: Pad a string on the left to a width (padStart)
- `text-zero-pad-number`: Format a number with leading zeros

## page count
- `std-math-ceil`: Round up with ceil, for the number of pages

## pagination
- `std-math-ceil`: Round up with ceil, for the number of pages

## pair
- `generic-record`: Declare a generic record
- `map-record-key`: Use a pair of values as a map key
- `record-return-several`: Return several values from a function

## pair key
- `map-record-key`: Use a pair of values as a map key

## pair<a, b>
- `generic-record`: Declare a generic record

## pairs
- `loop-all-pairs`: Loop over every pair of elements once
- `loop-two-lists`: Loop over two lists together
- `map-from-two-lists`: Build a map from a list of keys and a list of values

## palindrome
- `text-palindrome`: Check whether a word is a palindrome

## panic
- `error-uncaught`: What happens after an error nobody catches

## parallel
- `std-parallel-map-results`: Keep going when some elements fail, with mapResults

## parallel all
- `std-parallel-all`: Run a few different tasks at once and get every result

## parallel for
- `async-pool-for`: Run a loop's iterations on a pool of workers
- `std-parallel-range`: Compute f(i) for a range of indices in parallel

## parallel foreach
- `std-parallel-for-each`: Check every element on the pool and stop at the first failure

## parallel iteration
- `loop-two-lists`: Loop over two lists together

## parallel loop
- `async-pool-for`: Run a loop's iterations on a pool of workers

## parallel map
- `std-parallel-map`: Apply a function to every element on several threads
- `std-parallel-map-blocking`: Run a parallel map from top-level code
- `std-streams-map-async`: Call an async function on each item, a few at a time

## parallel range
- `std-parallel-range`: Compute f(i) for a range of indices in parallel

## parallel reduction
- `std-parallel-sum`: Add up a function over a range of indices in parallel

## parallel requests
- `async-future-all`: Run several async calls at once and wait for all of them

## parallel sum
- `std-parallel-sum`: Add up a function over a range of indices in parallel

## parallel tasks
- `async-pool-together`: Run two independent computations at the same time

## parallel.for
- `async-pool-for`: Run a loop's iterations on a pool of workers
- `std-parallel-range`: Compute f(i) for a range of indices in parallel
- `std-parallel-sum`: Add up a function over a range of indices in parallel

## parallel.foreach
- `std-parallel-for-each`: Check every element on the pool and stop at the first failure
- `std-parallel-map`: Apply a function to every element on several threads

## parameters
- `fn-declare`: Declare a function with typed parameters and a return type

## parametric polymorphism
- `generic-function`: Write a generic function

## params
- `fn-varargs`: Accept any number of arguments

## parent constructor
- `class-inheritance`: Extend a base class and call its constructor

## parent method
- `class-super-method`: Call the parent's version of an overridden method

## parity
- `num-even-odd`: Check whether a number is even or odd

## parse
- `text-between`: Extract the text between two markers

## parse args
- `recipe-command-line`: Parse a small command line of flags and options

## parse enum
- `enum-text`: Turn an enum into text and back

## parse number
- `text-parse-float`: Parse a decimal number from a string

## parse or null
- `text-parse-int-safely`: Parse a number that may be invalid (toIntOrNull)

## parse setting
- `text-key-value`: Split "key=value" text at the first separator

## parsefloat
- `text-parse-float`: Parse a decimal number from a string

## parseint
- `text-parse-int`: Parse an integer from a string

## part of string
- `text-substring`: Take a substring between two positions

## partial application
- `fn-return-function`: Return a function from a function

## partial failure
- `std-parallel-map-results`: Keep going when some elements fail, with mapResults

## partition
- `std-workers-bands`: Split a range of rows evenly between workers
- `text-key-value`: Split "key=value" text at the first separator

## pass by reference
- `class-pass-to-function`: Change an object inside a function

## pass function
- `fn-pass-named-function`: Pass a named function as an argument

## path
- `text-file-extension`: Get a file's extension (the text after the last dot)

## pattern guard
- `enum-guard`: Add a condition to a match arm (no guards)

## pattern matching
- `class-type-test`: Check an object's class at run time (is, as?, match)
- `enum-match`: Handle every case of an enum with match
- `enum-match-literal`: Match on specific payload values
- `enum-nested-pattern`: Match a record inside an enum payload
- `record-match`: Match on the fields of a record
- `text-match-string`: Switch on a string value

## pattern variable
- `enum-match-variable`: Compare a payload with a variable in a match

## payload value
- `enum-match-literal`: Match on specific payload values

## peek
- `list-stack-pop`: Use a list as a stack (push, peek, pop)
- `set-priority-queue`: Take items in priority order (priority queue)

## percent
- `num-percent`: Compute a percentage with integers

## percentage
- `num-percent`: Compute a percentage with integers

## performance
- `std-workers-affinity`: Ask for a worker to run on a performance core

## permit
- `std-sync-permit-release`: Give a permit back by hand and count free permits
- `std-sync-semaphore`: Limit how many async tasks run at once with a Semaphore
- `std-sync-semaphore-tryacquire`: Take a permit only if one is free right now

## permits
- `std-sync-permit-release`: Give a permit back by hand and count free permits

## persistentlist
- `std-parallel-immutable-results`: Return values a worker can hand back

## pi
- `std-math-pi`: Use the constant pi for the area and circumference of a circle

## pin thread
- `std-workers-affinity`: Ask for a worker to run on a performance core

## pinned pattern
- `enum-match-variable`: Compare a payload with a variable in a match

## pipe
- `fn-compose`: Combine two functions into one

## pipeline
- `fn-list-of-functions`: Keep functions in a list and run them in order

## placeholder
- `text-interpolate`: Insert variables into a string (string interpolation)

## platform
- `std-platform-target`: Choose code for the web build or the native build

## platform.system
- `std-platform-name`: Find out which operating system the program runs on

## plinq
- `std-parallel-map`: Apply a function to every element on several threads

## plural
- `text-pluralize`: Choose singular or plural in a message

## pluralize
- `text-pluralize`: Choose singular or plural in a message

## plus
- `list-concat`: Concatenate two lists
- `map-merge`: Merge two maps, the second one winning
- `text-concatenate`: Concatenate strings

## pojo
- `record-declare`: Declare a record (an immutable data type)

## polar
- `std-math-atan2`: Get the angle of a vector with atan2

## poll
- `set-deque-queue`: Use a first-in, first-out queue
- `set-priority-queue`: Take items in priority order (priority queue)

## polymorphism
- `class-override`: Override a method in a subclass
- `iface-list`: Keep objects of different classes in one list

## pool
- `std-parallel-pool`: Run parallel calls on a dedicated pool of workers

## pool for
- `async-pool-for`: Run a loop's iterations on a pool of workers

## pool together
- `async-pool-together`: Run two independent computations at the same time

## pop
- `list-stack-pop`: Use a list as a stack (push, peek, pop)
- `map-remove`: Remove a key and use its value

## pop(i)
- `list-remove-at`: Remove elements at given positions

## popfront
- `recipe-queue-simulation`: Simulate customers waiting in a queue

## position
- `list-index-of`: Find the position of a value in a list
- `text-indexof`: Find the position of a substring

## positional constructor
- `error-fields-constructor`: Declare an error with fields and no constructor

## pow
- `num-int-power`: Raise an integer to a power
- `std-math-pow`: Raise a number to a power, for compound interest

## pow 0.5
- `num-square-root`: Compute a square root or a distance

## power
- `num-int-power`: Raise an integer to a power
- `std-math-pow`: Raise a number to a power, for compound interest

## prange
- `std-parallel-range`: Compute f(i) for a range of indices in parallel

## precision
- `num-money-cents`: Add money amounts without Float errors
- `num-round-to-decimals`: Round a Float to 2 decimal places, as a number

## predicate
- `generic-higher-order`: Write a generic function that takes a function
- `list-filter`: Keep the elements that match a condition (filter)
- `std-streams-filter`: Keep only some items of a stream with filter

## prefix
- `list-take-first-n`: Take the first n elements, even when the list is shorter
- `text-first-n`: Take the first N characters of a string, even a short one
- `text-starts-ends-with`: Check whether a string starts or ends with something

## prefix sum
- `loop-accumulate`: Keep a running total across a loop
- `recipe-running-total`: Compute running totals and a moving average of a list

## pretty print
- `print-nested-list`: Print a nested list as a grid

## primary constructor
- `class-constructor`: Declare a class with a constructor

## print
- `print-several-values`: Print several values on one line
- `print-values`: See what print shows for each kind of value

## print 2d list
- `print-nested-list`: Print a nested list as a grid

## print enum
- `print-enum`: Print an enum value with its type name

## print float
- `print-float`: Print a Float with its decimals (3.0, not 3)

## print list
- `print-list`: Print a list, with quotes around its strings

## print map
- `print-map-entries`: Print each key and value of a map

## print null
- `null-print`: Print a value that may be null
- `print-null`: Print a value that may be null

## print object
- `class-tostring`: Control how an object prints (toString)
- `print-object`: Make an object print nicely (toString)

## print record
- `print-record`: Print a record with its field names

## print without newline
- `print-same-line`: Print in a loop without a line break each time

## print()
- `print-empty-line`: Print an empty line

## printf
- `recipe-aligned-report`: Print a text report with aligned columns

## println
- `print-several-values`: Print several values on one line

## println()
- `print-empty-line`: Print an empty line

## priority queue
- `recipe-task-priority`: Process tasks in order of priority
- `set-priority-queue`: Take items in priority order (priority queue)

## priorityqueue
- `recipe-task-priority`: Process tasks in order of priority
- `set-priority-queue`: Take items in priority order (priority queue)

## private
Language keyword (declaration, Editors/Language/froglet-language.json).
- `class-private-field`: Make a field private

## private helper
- `fn-local-function`: Declare a helper function inside another function

## procedure
- `fn-void`: Write a function that returns nothing

## process.alive?
- `std-actors-status`: Check whether an actor runs and how often it restarted

## process.platform
- `std-platform-name`: Find out which operating system the program runs on

## producer consumer
- `std-sync-channel-for-await`: Send values through a channel and read them until it closes

## program stops
- `error-uncaught`: What happens after an error nobody catches

## progress
- `num-percent`: Compute a percentage with integers

## promise
- `async-declare`: Declare an async function and get its value

## promise.all
- `async-future-all`: Run several async calls at once and wait for all of them
- `std-parallel-all`: Run a few different tasks at once and get every result
- `std-streams-map-async`: Call an async function on each item, a few at a time

## promise.allsettled
- `std-parallel-all-results`: Run tasks at once and collect each success or failure

## promise.any
- `async-future-any`: Use whichever async call finishes first

## promise.race
- `async-future-any`: Use whichever async call finishes first
- `async-timeout`: Give up on a slow async call after a timeout

## promise.reject
- `async-future-resolved`: Return a Future without an async function

## promise.resolve
- `async-future-resolved`: Return a Future without an async function

## promise.then
- `async-then`: React to a Future's result with then

## promisify
- `async-future-from`: Wrap a callback API in a Future

## promotion
- `num-int-float-mix`: Multiply an Int by a Float

## propagate exception
- `error-rethrow`: Log an error and let it continue upwards

## property
- `class-field-defaults`: Give class fields default values

## protected
- `class-private-field`: Make a field private

## protocol
- `iface-implement`: Declare an interface and implement it in a class

## protocol inheritance
- `iface-extends`: Make one interface extend another

## protocols
- `iface-several`: Implement several interfaces in one class

## public
Listed under futureKeywords in Editors/Language/froglet-language.json.
No verified example writes it.

## pure virtual
- `class-abstract`: Declare an abstract class with an abstract method

## push
- `list-create-typed`: Create a list with an element type and add to it
- `list-stack-pop`: Use a list as a stack (push, peek, pop)
- `std-streams-generate`: Produce a stream from an async function with generate and push

## pushback
- `recipe-queue-simulation`: Simulate customers waiting in a queue

## put
- `map-set-update`: Replace the value of an existing key

## putall
- `map-merge`: Merge two maps, the second one winning

## pythagoras
- `num-square-root`: Compute a square root or a distance
- `std-math-sqrt`: Compute a square root, for the distance between two points

## qos
- `std-workers-affinity`: Ask for a worker to run on a performance core

## queue
- `loop-growing-list`: Loop over a list that grows during the loop (work list)
- `recipe-queue-simulation`: Simulate customers waiting in a queue
- `set-deque-queue`: Use a first-in, first-out queue
- `std-sync-channel-receive`: Receive single values from a channel

## quiet period
- `std-streams-debounce`: Keep only the last item of each burst with debounce

## quote
- `text-escapes`: Put quotes, tabs, backslashes or a dollar sign in a string

## quotes
- `print-list`: Print a list, with quotes around its strings

## quotient
- `num-divmod`: Split a quantity into quotient and remainder (minutes and seconds)

## race
- `async-timeout`: Give up on a slow async call after a timeout

## radians
- `std-math-sin-cos`: Find a point on a circle with sine and cosine
- `std-math-tan`: Use the tangent of an angle, for the height of a tree

## raii
- `error-defer`: Make sure cleanup runs on every exit with defer

## raise
- `error-rethrow`: Log an error and let it continue upwards
- `error-throw-catch`: Throw an error and catch it

## raise custom
- `error-custom-class`: Define your own error type

## range
- `iface-list`: Keep objects of different classes in one list
- `loop-range-exclusive`: Loop over the numbers from 1 to 5
- `num-range-inclusive`: Loop from 1 to N, N included
- `num-range-list`: Make a list of numbers from A to B by a step
- `recipe-temperature-table`: Print a conversion table with a stepped loop
- `text-substring`: Take a substring between two positions

## range of list
- `list-slice`: Take part of a list (slice)

## range()
- `loop-sum-range`: Sum the integers from 1 to n

## range(0, 11, 2)
- `loop-step`: Count by twos from 0 to 10

## range(1, 6)
- `loop-range-exclusive`: Loop over the numbers from 1 to 5

## range(10, 0, -1)
- `num-range-step-down`: Count down, or count by steps

## range(5, 0, -1)
- `loop-backwards`: Count down from 5 to 1

## range(len())
- `loop-list-indexes`: Loop over the indexes of a list

## rangeclosed
- `loop-sum-range`: Sum the integers from 1 to n
- `num-range-inclusive`: Loop from 1 to N, N included

## rangeto
- `loop-range-exclusive`: Loop over the numbers from 1 to 5

## rank
- `map-sort-by-value`: Sort a map's entries by value

## rate limit
- `std-streams-throttle`: Let at most one item through per interval with throttle
- `std-sync-semaphore`: Limit how many async tasks run at once with a Semaphore

## ratio
- `num-percent`: Compute a percentage with integers

## raw string
- `text-multiline`: Write a multi-line string

## rayon into_par_iter
- `std-parallel-range`: Compute f(i) for a range of indices in parallel

## rayon par_iter
- `async-pool-for`: Run a loop's iterations on a pool of workers
- `std-parallel-map`: Apply a function to every element on several threads

## rayon sum
- `std-parallel-sum`: Add up a function over a range of indices in parallel

## reactive stream
- `std-streams-collect`: Read a whole stream into a list

## readonly
Language keyword (declaration, Editors/Language/froglet-language.json).
- `class-readonly-field`: Make a field read-only after construction

## receive
- `std-sync-channel-receive`: Receive single values from a channel

## receiveasflow
- `std-streams-from-channel`: Turn a channel into a stream

## received
- `std-sync-channel-next`: Read a channel step by step with next() and Received

## record
- `map-record-key`: Use a pair of values as a map key
- `record-declare`: Declare a record (an immutable data type)

## record equality
- `record-list-field`: Compare records that hold lists

## record field
- `record-optional-field`: Give a record an optional field

## record in enum
- `enum-nested-pattern`: Match a record inside an enum payload

## record pattern
- `record-match`: Match on the fields of a record

## record update
- `record-with`: Change one field of a record (copy with a change)

## record with
- `recipe-command-line`: Parse a small command line of flags and options

## recursion
- `fn-recursion`: Write a recursive function (and memoize it)

## recursive enum
- `enum-recursive`: Build a recursive data type (an expression tree)

## recursive function
- `fn-recursion`: Write a recursive function (and memoize it)

## recv
- `std-sync-channel-receive`: Receive single values from a channel

## reduce
- `list-fold`: Combine all elements into one value (fold, reduce)
- `list-max-by`: Find the element with the largest field
- `list-sum`: Sum the numbers of a list
- `std-parallel-sum`: Add up a function over a range of indices in parallel

## ref
Language keyword (declaration, Editors/Language/froglet-language.json).
No verified example writes it.

## reference
- `list-copy`: Copy a list instead of sharing it

## reference semantics
- `class-copy-object`: Copy an object instead of sharing it

## reflection
- `std-store-fields`: Build store fields from a flat list of name, type and value

## refuse
- `std-store-policy`: Choose what a reload does with removed or retyped fields

## registered names
- `std-actors-lookup`: Find a running actor by its name

## registry
- `std-actors-lookup`: Find a running actor by its name

## rejected promise
- `async-try-catch`: Catch the error of an async call

## release
- `std-sync-permit-release`: Give a permit back by hand and count free permits

## reload policy
- `std-store-policy`: Choose what a reload does with removed or retyped fields

## rem_euclid
- `num-modulo-negative`: Wrap a negative number into a range (positive modulo)

## remainder
- `num-divmod`: Split a quantity into quotient and remainder (minutes and seconds)
- `num-even-odd`: Check whether a number is even or odd
- `num-modulo-negative`: Wrap a negative number into a range (positive modulo)

## remove
- `map-remove`: Remove a key and use its value

## remove by index
- `list-remove-at`: Remove elements at given positions

## remove duplicates
- `list-distinct`: Remove duplicates from a list, keeping the order

## remove entries
- `map-filter`: Keep the entries of a map that match a condition

## remove key
- `map-remove`: Remove a key and use its value

## remove nulls
- `null-filter-list`: Remove the nulls from a list

## remove spaces
- `text-trim`: Trim whitespace from both ends

## remove value
- `list-remove-value`: Remove a value from a list

## remove while iterating
- `list-remove-matching`: Remove every element that matches a condition
- `loop-remove-while-looping`: Remove elements of a list while walking it

## remove(element)
- `list-remove-value`: Remove a value from a list

## removeall
- `list-remove-matching`: Remove every element that matches a condition
- `set-difference`: Remove from a set the values another set holds

## removeat
- `list-remove-at`: Remove elements at given positions
- `list-remove-value`: Remove a value from a list

## removeif
- `list-remove-matching`: Remove every element that matches a condition
- `loop-remove-while-looping`: Remove elements of a list while walking it
- `map-filter`: Keep the entries of a map that match a condition

## removelast
- `list-stack-pop`: Use a list as a stack (push, peek, pop)

## removeprefix
- `text-remove-prefix`: Remove a prefix from a string

## repeat
- `list-fill-n`: Create a list holding n copies of a value
- `loop-while`: Repeat while a condition holds
- `text-repeat`: Repeat a string N times

## replace
- `map-set-update`: Replace the value of an existing key
- `text-replace-all`: Replace every occurrence of a substring

## replace once
- `text-replace-first`: Replace only the first occurrence

## replace(…, 1)
- `text-replace-first`: Replace only the first occurrence

## replaceall
- `list-update-in-place`: Change every element of a list in place
- `map-update-all`: Change every value of a map
- `text-replace-all`: Replace every occurrence of a substring

## replacefirst
- `text-replace-first`: Replace only the first occurrence

## replacefirstchar
- `text-capitalize`: Capitalize the first letter of a string

## replicate
- `text-repeat`: Repeat a string N times

## reply
- `std-actors-call`: Ask an actor a question and wait for its answer

## report
- `recipe-aligned-report`: Print a text report with aligned columns

## report card
- `recipe-grade-book`: Average students' grades and assign letter grades

## repr
- `print-list`: Print a list, with quotes around its strings
- `print-values`: See what print shows for each kind of value

## request reply
- `std-actors-call`: Ask an actor a question and wait for its answer

## require
- `error-throw-expression`: Fail when a value is missing

## requirenotnull
- `null-require`: Turn a nullable value into a non-null one, or fail

## reset
- `std-store-policy`: Choose what a reload does with removed or retyped fields

## resize
- `list-fill-n`: Create a list holding n copies of a value

## resource cleanup
- `error-finally`: Run cleanup code whether or not an error happens

## responsive layout
- `std-platform-form`: Adapt a layout to a phone, a tablet or a desktop

## rest
- `text-substring-from`: Get the rest of a string from a position

## rest parameter
- `fn-varargs`: Accept any number of arguments

## restart
- `std-actors-supervisor`: Restart an actor that fails with a Supervisor

## restart intensity
- `std-actors-gave-up`: Find out that a Supervisor gave up

## restart strategy
- `std-actors-one-for-all`: Restart every actor of a group when one fails

## restartcount
- `std-actors-status`: Check whether an actor runs and how often it restarted

## restarted
- `std-actors-supervisor-events`: Listen to what a Supervisor does

## restarts
- `std-actors-status`: Check whether an actor runs and how often it restarted

## restrict globals
- `module-exclude-std`: Use only the standard-library names you list

## result
- `async-then`: React to a Future's result with then
- `error-result`: Return a success or an error value (Result)
- `recipe-bank-account`: Model a bank account that refuses overdrafts
- `recipe-inventory`: Keep an inventory with stock that cannot go below zero
- `std-parallel-all-results`: Run tasks at once and collect each success or failure
- `std-parallel-map-results`: Keep going when some elements fail, with mapResults

## result error type
- `error-enum-errors`: Describe the possible errors with an enum

## result to exception
- `error-result-to-throw`: Turn a Result into a thrown error

## result.failure
- `error-throw-to-result`: Turn a thrown error into a Result

## retain
- `list-remove-matching`: Remove every element that matches a condition

## retainall
- `list-remove-matching`: Remove every element that matches a condition
- `set-union-intersection`: Compute the union and intersection of two sets

## rethrow
- `error-question-mark`: Pass an error up to the caller with ?
- `error-rethrow`: Log an error and let it continue upwards

## return
Language keyword (control, Editors/Language/froglet-language.json).
Examples that write it (text match): `num-even-odd`, `num-abs`, `list-take-first-n` and 226 more.

## return from loop
- `loop-nested-exit`: Leave two nested loops at once

## return from match
- `enum-match-block`: Run several statements in a match arm

## return function
- `fn-return-function`: Return a function from a function

## return null
- `null-return-none`: Return null when a function has no result

## return two values
- `record-return-several`: Return several values from a function

## return type
- `fn-declare`: Declare a function with typed parameters and a return type

## return@foreach
- `loop-break`: Stop a loop at the first match
- `loop-continue`: Skip some passes of a loop

## return_exceptions
- `std-parallel-map-results`: Keep going when some elements fail, with mapResults

## reverse
- `list-reverse`: Reverse a list
- `text-reverse`: Reverse a string

## reverse compare
- `text-palindrome`: Check whether a word is a palindrome

## reverse map
- `map-invert`: Invert a map (swap keys and values)

## reverse order
- `list-sort-descending`: Sort a list in descending order

## reverse range
- `loop-backwards`: Count down from 5 to 1
- `num-range-step-down`: Count down, or count by steps

## reverse string
- `text-reverse`: Reverse a string

## reverse=true
- `list-sort-descending`: Sort a list in descending order

## reversed
- `list-reverse`: Reverse a list
- `loop-backwards`: Count down from 5 to 1
- `text-reverse`: Reverse a string

## rfind
- `text-last-index-of`: Find the last occurrence of a substring

## right
- `text-last-n`: Take the last N characters of a string

## rindex
- `text-last-index-of`: Find the last occurrence of a substring

## ring buffer
- `set-deque-window`: Keep only the last n values (a sliding window)

## rint
- `std-math-round`: Round a Float to the nearest Int

## rjust
- `recipe-aligned-report`: Print a text report with aligned columns
- `text-pad-left`: Pad a string on the left to a width (padStart)

## round
- `num-round-half`: Round halves (2.5, -2.5) the way you expect
- `num-round-to-int`: Round a Float to the nearest integer
- `std-math-round`: Round a Float to the nearest Int

## round down
- `num-floor-ceil`: Round down (floor) and up (ceil)
- `std-math-floor`: Round down with floor, for the grid cell of a position

## round half
- `num-round-half`: Round halves (2.5, -2.5) the way you expect

## round to 2 decimals
- `num-fixed-decimals`: Show a number with a fixed number of decimals

## round to decimals
- `num-round-to-decimals`: Round a Float to 2 decimal places, as a number

## round up
- `num-floor-ceil`: Round down (floor) and up (ceil)
- `std-math-ceil`: Round up with ceil, for the number of pages

## round(x, 2)
- `num-round-to-decimals`: Round a Float to 2 decimal places, as a number

## rounding
- `num-floor-division`: Divide negative integers rounding down (floor division)
- `std-math-round`: Round a Float to the nearest Int

## rounding mode
- `num-round-half`: Round halves (2.5, -2.5) the way you expect

## roundtoint
- `num-round-to-int`: Round a Float to the nearest integer

## row sums
- `loop-nested-grid`: Loop over the rows and cells of a grid

## rows
- `loop-nested-grid`: Loop over the rows and cells of a grid
- `print-nested-list`: Print a nested list as a grid

## run tasks
- `std-parallel-all`: Run a few different tasks at once and get every result

## runblocking
- `async-entry-point`: Start async code from the top level of a file

## runcatching
- `error-throw-to-result`: Turn a thrown error into a Result

## running total
- `loop-accumulate`: Keep a running total across a loop
- `recipe-running-total`: Compute running totals and a moving average of a list

## runtime error
- `error-runtime-errors`: Catch built-in run-time errors (index, division by zero)

## runtime type
- `print-type`: Print the type of a value

## rust ?
- `error-question-mark`: Pass an error up to the caller with ?

## rx
- `std-streams-map`: Transform every item of a stream with map

## rxjs debouncetime
- `std-streams-debounce`: Keep only the last item of each burst with debounce

## s[-n:]
- `text-last-n`: Take the last N characters of a string

## s[::-1]
- `text-reverse`: Reverse a string

## s[:n]
- `text-first-n`: Take the first N characters of a string, even a short one

## s[i]
- `text-char-at`: Get the character at an index

## s[n:]
- `text-substring-from`: Get the rest of a string from a position

## safe call
- `null-safe-chain`: Chain lookups that may each be missing
- `null-typed-safe-call`: Call a method on a value read with get

## safe cast
- `iface-type-test`: Check whether a value implements an interface
- `null-safe-cast`: Cast a value only when it has the right type

## safe divide
- `num-division-by-zero`: Divide without crashing when the divisor is zero

## safe get
- `list-safe-index`: Read an index that may be out of range

## safe parse
- `text-parse-int-safely`: Parse a number that may be invalid (toIntOrNull)

## same elements
- `list-equal-contents`: Compare two lists by their contents

## same line
- `print-same-line`: Print in a loop without a line break each time

## same name
- `fn-overload`: Overload a function on parameter types

## sample
- `std-streams-throttle`: Let at most one item through per interval with throttle

## scan
- `loop-accumulate`: Keep a running total across a loop
- `recipe-running-total`: Compute running totals and a moving average of a list

## scheduling
- `recipe-task-priority`: Process tasks in order of priority
- `set-priority-queue`: Take items in priority order (priority queue)

## schema migration
- `std-store-change`: Migrate a store field when a reload changes its type

## scientific notation
- `print-large-small-float`: Print a very large or very small Float without an exponent

## scope exit
- `error-defer`: Make sure cleanup runs on every exit with defer

## scores
- `recipe-grade-book`: Average students' grades and assign letter grades

## sealed class
- `enum-payload`: Give enum cases values (payloads)
- `generic-enum`: Declare a generic enum

## sealed error
- `error-enum-errors`: Describe the possible errors with an enum

## search
- `list-find-first`: Find the first element that matches a condition
- `list-index-of`: Find the position of a value in a list
- `text-contains`: Check whether a string contains another
- `text-indexof`: Find the position of a substring

## search as you type
- `std-streams-debounce`: Keep only the last item of each burst with debounce

## search from end
- `text-last-index-of`: Find the last occurrence of a substring

## secondary constructor
- `class-named-constructor`: Add a second, named constructor

## select
- `async-future-any`: Use whichever async call finishes first
- `list-filter`: Keep the elements that match a condition (filter)
- `list-map`: Transform every element into a new list (map)
- `std-streams-map`: Transform every item of a stream with map
- `std-streams-merge`: Merge several streams into one as items arrive

## selective import
- `module-import-names`: Import a few names from a module

## selectmany
- `list-flatten`: Flatten a list of lists

## self
- `class-call-own-method`: Call one method from another in the same class
- `class-this-required`: Read and change a field inside a method

## self in closure
- `fn-capture-this`: Change an object's field from a lambda made in a method

## semaphore
- `std-sync-permit-release`: Give a permit back by hand and count free permits
- `std-sync-semaphore`: Limit how many async tasks run at once with a Semaphore
- `std-sync-semaphore-tryacquire`: Take a permit only if one is free right now

## send
- `std-actors-spawn-send`: Start an actor and send it messages
- `std-parallel-immutable-results`: Return values a worker can hand back

## sentinel
- `null-return-none`: Return null when a function has no result

## separator
- `print-several-values`: Print several values on one line
- `text-join`: Join a list of strings with a separator
- `text-split`: Split a string on a separator

## sequence
- `num-range-list`: Make a list of numbers from A to B by a step

## sequenceequal
- `list-equal-contents`: Compare two lists by their contents

## serialization
- `std-store-fields`: Build store fields from a flat list of name, type and value

## set
- `map-set-update`: Replace the value of an existing key
- `set-create-add`: Create a set and add values to it

## set difference
- `set-difference`: Remove from a set the values another set holds

## set of records
- `record-map-key`: Use a record as a map key

## set once
- `class-readonly-field`: Make a field read-only after construction

## set operations
- `set-union-intersection`: Compute the union and intersection of two sets

## set()
- `list-distinct`: Remove duplicates from a list, keeping the order
- `set-create-add`: Create a set and add values to it

## set(list)
- `set-membership`: Check membership quickly with a set built from a list

## set<t>
- `set-create-add`: Create a set and add values to it

## setdefault
- `map-group-by`: Group the elements of a list by a key
- `map-nested`: Add a value to a nested map

## setof
- `set-create-add`: Create a set and add values to it

## settimeout
- `async-sleep`: Wait for a while inside an async function

## several arguments
- `print-several-values`: Print several values on one line

## shadowing
- `enum-match-variable`: Compare a payload with a variable in a match

## shallow copy
- `class-copy-object`: Copy an object instead of sharing it
- `list-deep-copy`: Copy a list of lists so the inner lists are not shared

## shallow equality
- `record-list-field`: Compare records that hold lists

## shared counter
- `class-static-members`: Declare a static field and a static method

## shared implementation
- `iface-default-method`: Share a method body between implementations (no default methods)

## shift
- `set-deque-queue`: Use a first-in, first-out queue

## shift indexes
- `list-remove-at`: Remove elements at given positions

## shop
- `recipe-inventory`: Keep an inventory with stock that cannot go below zero

## short circuit
- `loop-break`: Stop a loop at the first match

## shorten
- `text-truncate-ellipsis`: Shorten a string with an ellipsis

## shutdown
- `std-parallel-pool`: Run parallel calls on a dedicated pool of workers

## side effect
- `class-pass-to-function`: Change an object inside a function

## side effects
- `std-parallel-for-each`: Check every element on the pool and stop at the first failure

## sign
- `num-abs`: Get the absolute value of an integer

## signature
- `fn-overload`: Overload a function on parameter types

## simulation
- `recipe-queue-simulation`: Simulate customers waiting in a queue

## sin
- `std-math-sin-cos`: Find a point on a circle with sine and cosine

## sine
- `std-math-sin-cos`: Find a point on a circle with sine and cosine

## singular
- `text-pluralize`: Choose singular or plural in a message

## sink
- `std-streams-generate`: Produce a stream from an async function with generate and push

## size
- `list-is-empty`: Create an empty list and test whether it is empty
- `map-is-empty`: Check whether a map is empty
- `text-length`: Get the length of a string

## skip
- `loop-continue`: Skip some passes of a loop
- `loop-step`: Count by twos from 0 to 10

## skip defaults
- `fn-named-args`: Pass arguments by name

## skip iteration
- `loop-continue`: Skip some passes of a loop

## skip null
- `null-filter-list`: Remove the nulls from a list
- `null-optional-loop`: Loop over a list that may be null

## sleep
- `async-cancel-timer`: Cancel a pending sleep so it never completes
- `async-sleep`: Wait for a while inside an async function

## slice
- `list-slice`: Take part of a list (slice)
- `text-substring`: Take a substring between two positions
- `text-substring-from`: Get the rest of a string from a position

## slice clamps
- `list-take-first-n`: Take the first n elements, even when the list is shorter

## slice copy
- `list-copy`: Copy a list instead of sharing it

## slice(-n)
- `text-last-n`: Take the last N characters of a string

## sliding window
- `recipe-running-total`: Compute running totals and a moving average of a list
- `set-deque-window`: Keep only the last n values (a sliding window)

## small float
- `print-large-small-float`: Print a very large or very small Float without an exponent

## smallest
- `list-min-max`: Find the smallest and largest value of a list
- `num-min-max`: Find the smallest and largest value (of a list too)

## smart cast
- `class-type-test`: Check an object's class at run time (is, as?, match)
- `null-check`: Check for null before using a value

## sort
- `list-sort-in-place`: Sort a list of numbers
- `record-sort-list`: Sort a list of records by a field
- `text-sort`: Sort a list of strings

## sort by key
- `list-sort-by-field`: Sort a list of records by a field

## sort by length
- `text-sort-by-length`: Sort strings by length

## sort by value
- `map-sort-by-value`: Sort a map's entries by value

## sort copy
- `recipe-statistics`: Compute the mean, median and standard deviation of numbers

## sort ignore case
- `text-sort-ignore-case`: Sort strings alphabetically, ignoring case

## sort keys
- `map-sorted-keys`: Iterate over a map in key order

## sort objects
- `list-sort-by-field`: Sort a list of records by a field

## sort strings
- `list-sort-strings-ignore-case`: Sort strings alphabetically, ignoring case
- `text-sort`: Sort a list of strings

## sort(compare)
- `list-sort-descending`: Sort a list in descending order

## sortby
- `list-sort-by-field`: Sort a list of records by a field
- `record-sort-list`: Sort a list of records by a field
- `text-sort-by-length`: Sort strings by length

## sortdescending
- `list-sort-descending`: Sort a list in descending order

## sorted
- `list-sort-in-place`: Sort a list of numbers
- `record-sort-list`: Sort a list of records by a field
- `text-sort`: Sort a list of strings

## sorted copy
- `list-sort-copy`: Sort a copy without changing the original

## sorted dict
- `set-sorted-map`: Keep a map sorted by key

## sorted keys
- `map-sorted-keys`: Iterate over a map in key order

## sorted set
- `set-sorted-set`: Keep values sorted and find the nearest one

## sorted()
- `list-sort-copy`: Sort a copy without changing the original

## sorted(d.items(), key=)
- `map-sort-by-value`: Sort a map's entries by value

## sorted(dict)
- `map-sorted-keys`: Iterate over a map in key order

## sortedby
- `list-sort-by-field`: Sort a list of records by a field
- `map-sort-by-value`: Sort a map's entries by value
- `record-sort-list`: Sort a list of records by a field
- `text-sort-by-length`: Sort strings by length

## sortedmap
- `set-sorted-map`: Keep a map sorted by key

## sortedset
- `set-sorted-set`: Keep values sorted and find the nearest one

## sortinplace
- `list-sort-in-place`: Sort a list of numbers

## space
- `print-several-values`: Print several values on one line

## spawn
- `async-detach`: Start an async task in the background and carry on
- `std-actors-spawn-send`: Start an actor and send it messages
- `std-workers-spawn-join`: Run a function on another thread and wait for its result

## splice
- `list-insert-at`: Insert an element at a position in a list
- `list-remove-at`: Remove elements at given positions
- `list-remove-value`: Remove a value from a list
- `list-slice`: Take part of a list (slice)

## split
- `text-split`: Split a string on a separator

## split once
- `text-key-value`: Split "key=value" text at the first separator

## split range
- `std-workers-bands`: Split a range of rows evenly between workers

## split whitespace
- `text-word-count`: Count the words in a sentence

## split words
- `recipe-word-frequency`: Count how often each word appears in a text

## splitext
- `text-file-extension`: Get a file's extension (the text after the last dot)

## spread
- `fn-varargs`: Accept any number of arguments
- `list-concat`: Concatenate two lists
- `list-copy`: Copy a list instead of sharing it
- `map-merge`: Merge two maps, the second one winning
- `record-with`: Change one field of a record (copy with a change)

## sqrt
- `num-square-root`: Compute a square root or a distance
- `std-math-sqrt`: Compute a square root, for the distance between two points

## sqrt(-1)
- `num-nan`: Check whether a Float is NaN

## square
- `num-int-power`: Raise an integer to a power

## square root
- `num-square-root`: Compute a square root or a distance
- `std-math-sqrt`: Compute a square root, for the distance between two points

## stable sort
- `list-sort-by-field`: Sort a list of records by a field
- `text-sort-by-length`: Sort strings by length

## stack
- `list-stack-pop`: Use a list as a stack (push, peek, pop)

## stack<t>
- `generic-class`: Write a generic container (no generic classes yet)

## standard deviation
- `recipe-statistics`: Compute the mean, median and standard deviation of numbers

## start end
- `text-substring`: Take a substring between two positions

## startswith
- `text-remove-prefix`: Remove a prefix from a string
- `text-starts-ends-with`: Check whether a string starts or ends with something

## state
- `fn-closure-counter`: Keep state in a closure

## state machine
- `recipe-state-machine`: Write a small state machine with an enum and match

## state snapshot
- `std-store-fields`: Build store fields from a flat list of name, type and value

## state transfer
- `std-store-change`: Migrate a store field when a reload changes its type

## static
Language keyword (declaration, Editors/Language/froglet-language.json).
- `class-static-members`: Declare a static field and a static method

## static factory
- `class-named-constructor`: Add a second, named constructor

## statistics
- `list-average`: Compute the average of a list of integers
- `recipe-statistics`: Compute the mean, median and standard deviation of numbers

## statistics.median
- `recipe-statistics`: Compute the mean, median and standard deviation of numbers

## status.waiting
- `print-enum`: Print an enum value with its type name

## std.actors
- `std-actors-call`: Ask an actor a question and wait for its answer
- `std-actors-exited`: Catch the error of an actor nobody supervises
- `std-actors-gave-up`: Find out that a Supervisor gave up
- `std-actors-lookup`: Find a running actor by its name
- `std-actors-one-for-all`: Restart every actor of a group when one fails
- `std-actors-spawn-send`: Start an actor and send it messages
- `std-actors-status`: Check whether an actor runs and how often it restarted
- `std-actors-supervisor`: Restart an actor that fails with a Supervisor
- and 2 more: `std-actors-supervisor-events`, `std-actors-trysend`

## std.math
- `module-include-alias`: Use a standard module under a short name
- `num-abs`: Get the absolute value of an integer
- `num-floor-ceil`: Round down (floor) and up (ceil)
- `num-round-to-int`: Round a Float to the nearest integer
- `num-square-root`: Compute a square root or a distance
- `recipe-statistics`: Compute the mean, median and standard deviation of numbers
- `std-math-abs`: Compare two Floats within a tolerance with abs
- `std-math-atan2`: Get the angle of a vector with atan2
- and 14 more: `std-math-ceil`, `std-math-exp`, `std-math-floor`, `std-math-hypot`, `std-math-isfinite`, `std-math-isnan`, `std-math-log`, `std-math-log10`, `std-math-pi`, `std-math-pow`, `std-math-round`, `std-math-sin-cos`, `std-math-sqrt`, `std-math-tan`

## std.memory
- `std-memory-collect`: Collect garbage at a loading screen or at the end of a frame
- `std-memory-pressure`: Drop a cache when the program is under memory pressure

## std.parallel
- `async-pool-for`: Run a loop's iterations on a pool of workers
- `async-pool-together`: Run two independent computations at the same time
- `std-parallel-all`: Run a few different tasks at once and get every result
- `std-parallel-all-results`: Run tasks at once and collect each success or failure
- `std-parallel-cancel`: Cancel a parallel call with a token
- `std-parallel-for-each`: Check every element on the pool and stop at the first failure
- `std-parallel-immutable-results`: Return values a worker can hand back
- `std-parallel-map`: Apply a function to every element on several threads
- and 5 more: `std-parallel-map-blocking`, `std-parallel-map-results`, `std-parallel-pool`, `std-parallel-range`, `std-parallel-sum`

## std.platform
- `std-platform-form`: Adapt a layout to a phone, a tablet or a desktop
- `std-platform-name`: Find out which operating system the program runs on
- `std-platform-target`: Choose code for the web build or the native build

## std.store
- `std-store-change`: Migrate a store field when a reload changes its type
- `std-store-fields`: Build store fields from a flat list of name, type and value
- `std-store-policy`: Choose what a reload does with removed or retyped fields

## std.streams
- `std-streams-cancel`: Stop reading a stream so its producer stops
- `std-streams-collect`: Read a whole stream into a list
- `std-streams-debounce`: Keep only the last item of each burst with debounce
- `std-streams-filter`: Keep only some items of a stream with filter
- `std-streams-foreach`: Run an action for each item of a stream
- `std-streams-from-channel`: Turn a channel into a stream
- `std-streams-generate`: Produce a stream from an async function with generate and push
- `std-streams-map`: Transform every item of a stream with map
- and 4 more: `std-streams-map-async`, `std-streams-merge`, `std-streams-take`, `std-streams-throttle`

## std.sync
- `std-sync-channel-capacity`: Make a sender wait while a bounded channel is full
- `std-sync-channel-close`: Close a channel and still read what it holds
- `std-sync-channel-for-await`: Send values through a channel and read them until it closes
- `std-sync-channel-next`: Read a channel step by step with next() and Received
- `std-sync-channel-receive`: Receive single values from a channel
- `std-sync-channel-trysend`: Offer a value to a full channel without waiting
- `std-sync-permit-release`: Give a permit back by hand and count free permits
- `std-sync-semaphore`: Limit how many async tasks run at once with a Semaphore
- and 1 more: `std-sync-semaphore-tryacquire`

## std.workers
- `std-workers-affinity`: Ask for a worker to run on a performance core
- `std-workers-bands`: Split a range of rows evenly between workers
- `std-workers-channel`: Send values from a worker thread over a WorkerChannel
- `std-workers-join-blocking`: Wait for a worker from top-level code
- `std-workers-spawn-join`: Run a function on another thread and wait for its result

## std::thread
- `std-workers-spawn-join`: Run a function on another thread and wait for its result

## stdout.write
- `print-same-line`: Print in a loop without a line break each time

## step
- `loop-step`: Count by twos from 0 to 10
- `num-range-list`: Make a list of numbers from A to B by a step
- `num-range-step-down`: Count down, or count by steps
- `recipe-temperature-table`: Print a conversion table with a stepped loop

## steps
- `fn-list-of-functions`: Keep functions in a list and run them in order

## stock
- `recipe-inventory`: Keep an inventory with stock that cannot go below zero

## stop
- `std-actors-status`: Check whether an actor runs and how often it restarted
- `std-parallel-cancel`: Cancel a parallel call with a token

## stop early
- `loop-break`: Stop a loop at the first match

## stop producer
- `std-streams-cancel`: Stop reading a stream so its producer stops

## store fields
- `std-store-fields`: Build store fields from a flat list of name, type and value

## store var
- `std-store-change`: Migrate a store field when a reload changes its type

## str
- `list-join-numbers`: Join a list of numbers into a string
- `null-print`: Print a value that may be null
- `text-concatenate`: Concatenate strings
- `text-number-to-string`: Convert a number to a string

## str * n
- `text-repeat`: Repeat a string N times

## str.count
- `text-count-occurrences`: Count how many times a substring occurs

## str.replace
- `text-replace-all`: Replace every occurrence of a substring

## str.split
- `text-split`: Split a string on a separator

## str.title
- `text-title-case`: Capitalize every word of a sentence

## strategy
- `fn-map-of-functions`: Pick a function by name from a map (dispatch table)

## strcmp
- `text-compare-order`: Compare two strings alphabetically (compareTo)

## stream
- `std-streams-cancel`: Stop reading a stream so its producer stops
- `std-streams-collect`: Read a whole stream into a list
- `std-streams-debounce`: Keep only the last item of each burst with debounce
- `std-streams-filter`: Keep only some items of a stream with filter
- `std-streams-foreach`: Run an action for each item of a stream
- `std-streams-from-channel`: Turn a channel into a stream
- `std-streams-map`: Transform every item of a stream with map
- `std-streams-take`: Take the first few matching items of a stream
- and 1 more: `std-streams-throttle`

## streamof
- `std-streams-collect`: Read a whole stream into a list

## stride
- `loop-step`: Count by twos from 0 to 10

## string addition
- `text-concatenate`: Concatenate strings

## string buffer
- `text-build-in-loop`: Build a string piece by piece in a loop (StringBuilder)

## string enum
- `enum-plain`: Declare a simple enum

## string equality
- `text-equals-ignore-case`: Compare two strings for equality, ignoring case

## string interpolation
- `null-print`: Print a value that may be null

## string iteration
- `loop-string-chars`: Loop over the characters of a string

## string representation
- `class-tostring`: Control how an object prints (toString)
- `print-object`: Make an object print nicely (toString)

## string switch
- `text-match-string`: Switch on a string value

## string template
- `loop-for-each`: Loop over the elements of a list
- `text-interpolate`: Insert variables into a string (string interpolation)

## string to float
- `text-parse-float`: Parse a decimal number from a string

## string to int
- `text-parse-int`: Parse an integer from a string

## string()
- `text-number-to-string`: Convert a number to a string

## string.case_insensitive_order
- `list-sort-strings-ignore-case`: Sort strings alphabetically, ignoring case

## string.format
- `num-fixed-decimals`: Show a number with a fixed number of decimals
- `recipe-aligned-report`: Print a text report with aligned columns
- `text-interpolate-expression`: Put an expression inside a string template
- `text-zero-pad-number`: Format a number with leading zeros

## string.join
- `text-join`: Join a list of strings with a separator

## string.repeat
- `text-repeat`: Repeat a string N times

## string.split
- `text-split`: Split a string on a separator

## string?
- `null-declare`: Declare a variable that may be absent
- `print-null`: Print a value that may be null
- `text-null-or-empty`: Check a nullable string for null or empty

## stringbuilder
- `text-build-in-loop`: Build a string piece by piece in a loop (StringBuilder)

## stringbuilder.reverse
- `text-reverse`: Reverse a string

## strip
- `text-is-blank`: Check whether a string is empty or only spaces
- `text-trim`: Trim whitespace from both ends

## strip prefix
- `text-remove-prefix`: Remove a prefix from a string

## strlen
- `text-length`: Get the length of a string

## strpos
- `text-indexof`: Find the position of a substring

## strstr
- `text-contains`: Check whether a string contains another

## struct
Language keyword (declaration, Editors/Language/froglet-language.json).
- `class-pass-to-function`: Change an object inside a function
- `print-record`: Print a record with its field names
- `record-declare`: Declare a record (an immutable data type)

## structural equality
- `record-equality`: Compare two records by value

## structured concurrency
- `async-pool-together`: Run two independent computations at the same time

## structuredclone
- `list-deep-copy`: Copy a list of lists so the inner lists are not shared

## students
- `recipe-grade-book`: Average students' grades and assign letter grades

## sub
- `text-replace-all`: Replace every occurrence of a substring

## sub count
- `text-replace-first`: Replace only the first occurrence

## sub-interface
- `iface-extends`: Make one interface extend another

## subclass
- `class-inheritance`: Extend a base class and call its constructor
- `class-override`: Override a method in a subclass

## subclass exception
- `error-custom-class`: Define your own error type

## sublist
- `list-slice`: Take part of a list (slice)

## subscribe
- `std-streams-foreach`: Run an action for each item of a stream

## subsequence
- `text-substring`: Take a substring between two positions

## substitute
- `text-replace-all`: Replace every occurrence of a substring

## substr
- `text-substring`: Take a substring between two positions

## substring
- `loop-string-chars`: Loop over the characters of a string
- `text-first-n`: Take the first N characters of a string, even a short one
- `text-substring`: Take a substring between two positions
- `text-substring-from`: Get the rest of a string from a position

## substringafter
- `text-key-value`: Split "key=value" text at the first separator

## substringbefore
- `text-key-value`: Split "key=value" text at the first separator

## substringbetween
- `text-between`: Extract the text between two markers

## subtract
- `set-difference`: Remove from a set the values another set holds

## suffix
- `list-last-n`: Take the last n elements of a list
- `text-file-extension`: Get a file's extension (the text after the last dot)
- `text-last-n`: Take the last N characters of a string
- `text-starts-ends-with`: Check whether a string starts or ends with something
- `text-substring-from`: Get the rest of a string from a position

## sum
- `list-sum`: Sum the numbers of a list
- `num-average`: Compute the average of a list of integers

## sum in loop
- `loop-accumulate`: Keep a running total across a loop

## sum maps
- `map-merge-counts`: Merge two count maps by adding their values

## sum of digits
- `num-digit-sum`: Sum the digits of an integer

## sum over range
- `std-parallel-sum`: Add up a function over a range of indices in parallel

## sum range
- `loop-sum-range`: Sum the integers from 1 to n

## sum()
- `list-sum`: Sum the numbers of a list

## sum(range())
- `loop-sum-range`: Sum the integers from 1 to n

## sumof
- `list-sum`: Sum the numbers of a list

## super
Language keyword (context, Editors/Language/froglet-language.json).
- `class-inheritance`: Extend a base class and call its constructor
- `class-super-method`: Call the parent's version of an overridden method

## super()
- `class-super-method`: Call the parent's version of an overridden method

## supertrait
- `iface-extends`: Make one interface extend another

## supervision
- `std-actors-one-for-all`: Restart every actor of a group when one fails

## supervision tree
- `std-actors-supervisor`: Restart an actor that fails with a Supervisor

## supervisor
- `std-actors-supervisor`: Restart an actor that fails with a Supervisor

## supervisor events
- `std-actors-supervisor-events`: Listen to what a Supervisor does

## supervisorevent
- `std-actors-supervisor-events`: Listen to what a Supervisor does

## supervisorgaveup
- `std-actors-gave-up`: Find out that a Supervisor gave up

## suspend fun
- `async-declare`: Declare an async function and get its value

## suspendcoroutine
- `async-future-from`: Wrap a callback API in a Future

## swap
- `list-swap`: Swap two elements of a list

## swap keys values
- `map-invert`: Invert a map (swap keys and values)

## swap text
- `text-replace-all`: Replace every occurrence of a substring

## switch
- `enum-match`: Handle every case of an enum with match
- `enum-no-methods`: Add a method to an enum
- `recipe-state-machine`: Write a small state machine with an enum and match
- `record-match`: Match on the fields of a record
- `text-match-string`: Switch on a string value

## switch case
- `enum-match-literal`: Match on specific payload values

## switch on string
- `fn-map-of-functions`: Pick a function by name from a map (dispatch table)

## switch statement
- `enum-match-block`: Run several statements in a match arm

## symmetric
- `text-palindrome`: Check whether a word is a palindrome

## synchronous
- `std-parallel-map-blocking`: Run a parallel map from top-level code

## system.gc
- `std-memory-collect`: Collect garbage at a loading screen or at the end of a frame

## system.out.print
- `print-same-line`: Print in a loop without a line break each time

## t?
- `null-declare`: Declare a variable that may be absent

## tab
- `text-escapes`: Put quotes, tabs, backslashes or a dollar sign in a string

## table
- `print-nested-list`: Print a nested list as a grid
- `print-table-row`: Print aligned table rows
- `recipe-aligned-report`: Print a text report with aligned columns
- `recipe-temperature-table`: Print a conversion table with a stepped loop

## tabular output
- `print-table-row`: Print aligned table rows

## tagged union
- `enum-payload`: Give enum cases values (payloads)

## tail
- `list-last-n`: Take the last n elements of a list
- `text-last-n`: Take the last N characters of a string
- `text-substring-from`: Get the rest of a string from a position

## take
- `list-take-first-n`: Take the first n elements, even when the list is shorter
- `map-remove`: Remove a key and use its value
- `std-streams-take`: Take the first few matching items of a stream
- `std-sync-channel-receive`: Receive single values from a channel
- `text-first-n`: Take the first N characters of a string, even a short one
- `text-truncate-ellipsis`: Shorten a string with an ellipsis

## take part
- `list-slice`: Take part of a list (slice)

## takelast
- `list-last-n`: Take the last n elements of a list
- `text-last-n`: Take the last N characters of a string

## tally
- `map-counter`: Count occurrences with a map

## tan
- `std-math-tan`: Use the tangent of an angle, for the height of a tree

## tangent
- `std-math-tan`: Use the tangent of an angle, for the height of a tree

## target
- `std-platform-target`: Choose code for the web build or the native build

## task
Listed under futureKeywords in Editors/Language/froglet-language.json.
- `async-declare`: Declare an async function and get its value

## task queue
- `recipe-task-priority`: Process tasks in order of priority

## task.delay
- `async-sleep`: Wait for a while inside an async function

## task.fromresult
- `async-future-resolved`: Return a Future without an async function

## task.run
- `async-detach`: Start an async task in the background and carry on

## task.whenall
- `async-future-all`: Run several async calls at once and wait for all of them

## task.whenany
- `async-future-any`: Use whichever async call finishes first
- `async-timeout`: Give up on a slow async call after a timeout

## taskcompletionsource
- `async-future-from`: Wrap a callback API in a Future

## tasks
- `std-parallel-all-results`: Run tasks at once and collect each success or failure

## tell
- `std-actors-spawn-send`: Start an actor and send it messages
- `std-actors-trysend`: Offer a message to an actor without waiting

## temp variable
- `list-swap`: Swap two elements of a list

## temperature conversion
- `recipe-temperature-table`: Print a conversion table with a stepped loop

## template
- `generic-function`: Write a generic function

## template literal
- `text-interpolate-expression`: Put an expression inside a string template

## template method
- `class-abstract`: Declare an abstract class with an abstract method

## template string
- `text-interpolate`: Insert variables into a string (string interpolation)

## ternary
- `text-pluralize`: Choose singular or plural in a message

## text block
- `text-multiline`: Write a multi-line string

## then
- `async-then`: React to a Future's result with then
- `async-unobserved-error`: Handle the error of a task you do not await

## this
Language keyword (context, Editors/Language/froglet-language.json).
- `class-call-own-method`: Call one method from another in the same class
- `class-this-required`: Read and change a field inside a method

## this binding
- `fn-method-callback`: Pass an object's method as a callback

## thousands separator
- `text-thousands-separator`: Format a number with thousands separators

## thread
- `std-workers-spawn-join`: Run a function on another thread and wait for its result

## thread affinity
- `std-workers-affinity`: Ask for a worker to run on a performance core

## thread pool
- `std-parallel-map`: Apply a function to every element on several threads
- `std-parallel-map-blocking`: Run a parallel map from top-level code
- `std-parallel-pool`: Run parallel calls on a dedicated pool of workers

## thread.join
- `std-workers-join-blocking`: Wait for a worker from top-level code

## thread.sleep
- `async-sleep`: Wait for a while inside an async function

## thread.start
- `std-workers-spawn-join`: Run a function on another thread and wait for its result

## threadpoolexecutor
- `std-parallel-pool`: Run parallel calls on a dedicated pool of workers

## threads
- `std-workers-bands`: Split a range of rows evenly between workers

## throttle
- `std-streams-throttle`: Let at most one item through per interval with throttle

## throttletime
- `std-streams-throttle`: Let at most one item through per interval with throttle

## throw
Language keyword (control, Editors/Language/froglet-language.json).
- `error-throw-catch`: Throw an error and catch it

## throw;
- `error-rethrow`: Log an error and let it continue upwards

## tie
- `recipe-vote-tally`: Tally votes and find the winner, ties included

## tile index
- `std-math-floor`: Round down with floor, for the grid cell of a position

## timeout
- `async-timeout`: Give up on a slow async call after a timeout

## timer
- `async-cancel-timer`: Cancel a pending sleep so it never completes
- `async-sleep`: Wait for a while inside an async function

## times
- `text-repeat`: Repeat a string N times

## title
- `text-capitalize`: Capitalize the first letter of a string

## title case
- `text-title-case`: Capitalize every word of a sentence

## titlecase
- `text-title-case`: Capitalize every word of a sentence

## to
- `num-range-inclusive`: Loop from 1 to N, N included

## tobyte
- `num-byte-overflow`: Add to a Byte (UInt8) past 255

## tochararray
- `loop-string-chars`: Loop over the characters of a string
- `text-walk-characters`: Loop over the characters of a string

## todictionary
- `map-transform-values`: Build a new map with transformed values

## todouble
- `list-average`: Compute the average of a list of integers
- `num-average`: Compute the average of a list of integers
- `num-int-to-float`: Store a whole number as a Float
- `text-parse-float`: Parse a decimal number from a string

## tofixed
- `num-fixed-decimals`: Show a number with a fixed number of decimals
- `print-float`: Print a Float with its decimals (3.0, not 3)
- `print-large-small-float`: Print a very large or very small Float without an exponent

## together
- `loop-two-lists`: Loop over two lists together

## toint
- `text-parse-int`: Parse an integer from a string

## tointornull
- `text-parse-int-safely`: Parse a number that may be invalid (toIntOrNull)

## tokenize
- `text-split`: Split a string on a separator

## tokens
- `text-word-count`: Count the words in a sentence

## tolerance
- `num-float-compare`: Compare two Floats for equality
- `std-math-abs`: Compare two Floats within a tolerance with abs

## tolist
- `list-copy`: Copy a list instead of sharing it
- `std-streams-collect`: Read a whole stream into a list

## tolocalestring
- `text-thousands-separator`: Format a number with thousands separators

## tolower
- `text-contains-ignore-case`: Check whether a string contains another, ignoring case

## tolowercase
- `text-upper-lower`: Convert a string to upper or lower case

## tomap
- `map-from-two-lists`: Build a map from a list of keys and a list of values

## tomutablelist
- `list-copy`: Copy a list instead of sharing it

## top
- `map-sort-by-value`: Sort a map's entries by value

## top entry
- `map-max-value`: Find the key with the largest value

## top n
- `list-take-first-n`: Take the first n elements, even when the list is shorter

## top-level
- `std-parallel-map-blocking`: Run a parallel map from top-level code
- `std-workers-join-blocking`: Wait for a worker from top-level code

## top-level await
- `async-entry-point`: Start async code from the top level of a file

## top-level error
- `error-uncaught`: What happens after an error nobody catches

## toset
- `list-distinct`: Remove duplicates from a list, keeping the order
- `set-membership`: Check membership quickly with a set built from a list

## tosorted
- `list-sort-copy`: Sort a copy without changing the original

## tosortedmap
- `map-sorted-keys`: Iterate over a map in key order
- `set-sorted-map`: Keep a map sorted by key

## tostring
- `class-tostring`: Control how an object prints (toString)
- `enum-text`: Turn an enum into text and back
- `list-join-numbers`: Join a list of numbers into a string
- `null-print`: Print a value that may be null
- `print-enum`: Print an enum value with its type name
- `print-list`: Print a list, with quotes around its strings
- `print-object`: Make an object print nicely (toString)
- `print-values`: See what print shows for each kind of value
- and 1 more: `text-number-to-string`

## total
- `list-sum`: Sum the numbers of a list

## touppercase
- `text-upper-lower`: Convert a string to upper or lower case

## toutf8
- `text-char-code`: Get a character's code and turn a code back into a character

## trailing zeros
- `print-float`: Print a Float with its decimals (3.0, not 3)

## trait
- `iface-implement`: Declare an interface and implement it in a class

## trait default
- `iface-default-method`: Share a method body between implementations (no default methods)

## traits
- `iface-several`: Implement several interfaces in one class

## transform
- `list-map`: Transform every element into a new list (map)
- `std-streams-map`: Transform every item of a stream with map

## transform in place
- `list-update-in-place`: Change every element of a list in place
- `map-update-all`: Change every value of a map

## transform values
- `map-transform-values`: Build a new map with transformed values

## transitions
- `recipe-state-machine`: Write a small state machine with an enum and match

## transpose
- `recipe-matrix`: Multiply two matrices stored as lists of lists

## tree
- `enum-recursive`: Build a recursive data type (an expression tree)

## treemap
- `map-sorted-keys`: Iterate over a map in key order
- `set-sorted-map`: Keep a map sorted by key

## treeset
- `set-sorted-set`: Keep values sorted and find the nearest one

## trigonometry
- `std-math-sin-cos`: Find a point on a circle with sine and cosine
- `std-math-tan`: Use the tangent of an angle, for the height of a tree

## trim
- `text-trim`: Trim whitespace from both ends

## trimend
- `text-trim`: Trim whitespace from both ends

## trimleft
- `text-trim-start`: Trim only the start (left side) of a string

## trimstart
- `text-remove-prefix`: Remove a prefix from a string
- `text-trim`: Trim whitespace from both ends
- `text-trim-start`: Trim only the start (left side) of a string

## triple quotes
- `text-multiline`: Write a multi-line string

## true
Language keyword (literals, Editors/Language/froglet-language.json).
Examples that write it (text match): `print-several-values`, `print-values`, `text-palindrome` and 9 more.

## truncate
- `num-floor-ceil`: Round down (floor) and up (ceil)
- `num-floor-division`: Divide negative integers rounding down (floor division)
- `num-round-to-int`: Round a Float to the nearest integer
- `std-math-floor`: Round down with floor, for the grid cell of a position
- `text-first-n`: Take the first N characters of a string, even a short one
- `text-truncate-ellipsis`: Shorten a string with an ellipsis

## truthiness
- `null-vs-empty`: Tell an absent value from an empty string

## try
Language keyword (control, Editors/Language/froglet-language.json).
- `error-result`: Return a success or an error value (Result)
- `error-throw-to-result`: Turn a thrown error into a Result

## try cast
- `null-safe-cast`: Cast a value only when it has the right type

## try catch
- `async-try-catch`: Catch the error of an async call
- `error-throw-catch`: Throw an error and catch it

## try finally
- `error-finally`: Run cleanup code whether or not an error happens
- `std-sync-semaphore`: Limit how many async tasks run at once with a Semaphore

## try operator
- `error-question-mark`: Pass an error up to the caller with ?

## try_acquire
- `std-sync-semaphore-tryacquire`: Take a permit only if one is free right now

## try_send
- `std-sync-channel-trysend`: Offer a value to a full channel without waiting

## tryacquire
- `std-sync-semaphore-tryacquire`: Take a permit only if one is free right now

## trylock
- `std-sync-semaphore-tryacquire`: Take a permit only if one is free right now

## tryparse
- `text-parse-int-safely`: Parse a number that may be invalid (toIntOrNull)

## trysend
- `std-actors-trysend`: Offer a message to an actor without waiting
- `std-sync-channel-trysend`: Offer a value to a full channel without waiting

## tuple
- `generic-record`: Declare a generic record
- `record-return-several`: Return several values from a function

## tuple key
- `map-record-key`: Use a pair of values as a map key
- `record-map-key`: Use a record as a map key

## tuple swap
- `list-swap`: Swap two elements of a list

## turbofish
- `generic-explicit-type`: Give a generic function's type argument explicitly

## turnstile
- `recipe-state-machine`: Write a small state machine with an enum and match

## two decimal places
- `num-fixed-decimals`: Show a number with a fixed number of decimals
- `num-round-to-decimals`: Round a Float to 2 decimal places, as a number

## two lists
- `loop-two-lists`: Loop over two lists together
- `map-from-two-lists`: Build a map from a list of keys and a list of values

## two pointers
- `text-palindrome`: Check whether a word is a palindrome

## two-dimensional array
- `list-grid-create`: Create a two-dimensional grid (list of lists)

## type
- `print-type`: Print the type of a value

## type annotation
- `generic-explicit-type`: Give a generic function's type argument explicitly
- `null-typed-safe-call`: Call a method on a value read with get

## type bound
- `generic-compare`: Compare values of a generic type

## type check
- `class-type-test`: Check an object's class at run time (is, as?, match)
- `null-safe-cast`: Cast a value only when it has the right type

## type guard
- `null-check`: Check for null before using a value

## type inference
- `num-int-to-float`: Store a whole number as a Float

## type parameter
- `generic-enum`: Declare a generic enum
- `generic-function`: Write a generic function

## type parameter on class
- `generic-class`: Write a generic container (no generic classes yet)

## type parameters
- `generic-record`: Declare a generic record

## type test
- `iface-type-test`: Check whether a value implements an interface

## type(x)
- `print-type`: Print the type of a value

## typed catch
- `error-typed-catch`: Catch different error types differently

## typed errors
- `error-enum-errors`: Describe the possible errors with an enum

## typed function
- `fn-declare`: Declare a function with typed parameters and a return type

## typeof
- `num-int-float-mix`: Multiply an Int by a Float
- `print-enum`: Print an enum value with its type name
- `print-type`: Print the type of a value

## ucfirst
- `text-capitalize`: Capitalize the first letter of a string

## ucwords
- `text-title-case`: Capitalize every word of a sentence

## uint8
- `num-byte-overflow`: Add to a Byte (UInt8) past 255

## uname
- `std-platform-name`: Find out which operating system the program runs on

## unawaited
- `async-detach`: Start an async task in the background and carry on

## uncaught exception
- `error-uncaught`: What happens after an error nobody catches

## undefined
- `map-get-missing`: Read a key that may be missing
- `null-declare`: Declare a variable that may be absent

## underpressure
- `std-memory-pressure`: Drop a cache when the program is under memory pressure

## unhandled error
- `error-uncaught`: What happens after an error nobody catches

## unhandled rejection
- `async-unobserved-error`: Handle the error of a task you do not await

## union
- `map-merge`: Merge two maps, the second one winning
- `set-union-intersection`: Compute the union and intersection of two sets

## union type
- `enum-plain`: Declare a simple enum

## uniq
- `list-distinct`: Remove duplicates from a list, keeping the order

## unique
- `list-distinct`: Remove duplicates from a list, keeping the order

## unique values
- `set-create-add`: Create a set and add values to it

## unit
- `fn-void`: Write a function that returns nothing

## unsigned
- `num-byte-overflow`: Add to a Byte (UInt8) past 255

## unsubscribe
- `std-streams-cancel`: Stop reading a stream so its producer stops

## until
- `loop-range-exclusive`: Loop over the numbers from 1 to 5
- `num-range-inclusive`: Loop from 1 to N, N included

## unwrap
- `error-match-result`: Get the value out of a Result
- `error-result-to-throw`: Turn a Result into a thrown error
- `null-require`: Turn a nullable value into a non-null one, or fail

## unwrap_or
- `null-optional-type`: Use Optional instead of a nullable type

## update
- `map-merge`: Merge two maps, the second one winning
- `map-set-update`: Replace the value of an existing key

## update in place
- `list-update-in-place`: Change every element of a list in place

## update values
- `map-update-all`: Change every value of a map

## upper
- `text-upper-lower`: Convert a string to upper or lower case

## uppercase
- `text-upper-lower`: Convert a string to upper or lower case

## urgency
- `recipe-task-priority`: Process tasks in order of priority

## use
Language keyword (declaration, Editors/Language/froglet-language.json).
No verified example writes it.

## using
Language keyword (declaration, Editors/Language/froglet-language.json).
- `error-defer`: Make sure cleanup runs on every exit with defer
- `module-include-alias`: Use a standard module under a short name
- `std-sync-semaphore`: Limit how many async tasks run at once with a Semaphore

## using static
- `module-include-all`: Bring every function of a module into scope

## utf8
- `text-length`: Get the length of a string

## v?
- `map-get-nullable`: Tell a missing key from a stored default value

## val
- `class-readonly-field`: Make a field read-only after construction

## val in interface
- `iface-property`: Require a property in an interface

## validate digits
- `text-parse-int-safely`: Parse a number that may be invalid (toIntOrNull)

## validation
- `recipe-inventory`: Keep an inventory with stock that cannot go below zero
- `std-parallel-for-each`: Check every element on the pool and stop at the first failure

## value
- `error-match-result`: Get the value out of a Result

## value equality
- `class-equals-hashcode`: Compare two objects by value (equals and hashCode)
- `record-equality`: Compare two records by value

## value object
- `record-declare`: Declare a record (an immutable data type)

## value type
- `class-pass-to-function`: Change an object inside a function

## valueof
- `enum-text`: Turn an enum into text and back

## values
- `map-keys-values-list`: Get the keys and the values of a map as lists
- `print-values`: See what print shows for each kind of value

## values()
- `enum-all-values`: List every value of an enum
- `map-keys-values-list`: Get the keys and the values of a map as lists

## var
Language keyword (declaration, Editors/Language/froglet-language.json).
- `null-typed-safe-call`: Call a method on a value read with get

## var capture
- `fn-loop-capture`: Capture a loop variable in a lambda

## vararg
- `fn-varargs`: Accept any number of arguments

## varargs
- `fn-varargs`: Accept any number of arguments

## variable key
- `map-create-literal`: Create a map literal whose key comes from a variable

## variadic
- `fn-varargs`: Accept any number of arguments

## variant
- `enum-payload`: Give enum cases values (payloads)
- `print-enum`: Print an enum value with its type name

## vector length
- `std-math-hypot`: Measure the length of a vector without overflow

## virtual method
- `class-override`: Override a method in a subclass

## void
- `fn-void`: Write a function that returns nothing

## vote tally
- `recipe-vote-tally`: Tally votes and find the winner, ties included

## wait
Listed under futureKeywords in Editors/Language/froglet-language.json.
- `async-sleep`: Wait for a while inside an async function

## waiting
- `std-sync-permit-release`: Give a permit back by hand and count free permits

## warehouse
- `recipe-inventory`: Keep an inventory with stock that cannot go below zero

## wc
- `text-word-count`: Count the words in a sentence

## web build
- `std-platform-target`: Choose code for the web build or the native build

## when
Listed under futureKeywords in Editors/Language/froglet-language.json.
- `enum-match`: Handle every case of an enum with match
- `record-match`: Match on the fields of a record
- `text-match-string`: Switch on a string value

## when block
- `enum-match-block`: Run several statements in a match arm

## when guard
- `enum-guard`: Add a condition to a match arm (no guards)

## where
- `list-filter`: Keep the elements that match a condition (filter)
- `map-filter`: Keep the entries of a map that match a condition
- `std-streams-filter`: Keep only some items of a stream with filter

## where clause
- `enum-guard`: Add a condition to a match arm (no guards)

## where t
- `generic-compare`: Compare values of a generic type

## where()
- `list-filter`: Keep the elements that match a condition (filter)

## whereis
- `std-actors-lookup`: Find a running actor by its name

## while
Language keyword (control, Editors/Language/froglet-language.json).
- `loop-while`: Repeat while a condition holds

## while index
- `loop-remove-while-looping`: Remove elements of a list while walking it

## while loop
- `loop-growing-list`: Loop over a list that grows during the loop (work list)

## while true
- `loop-while`: Repeat while a condition holds

## whitespace
- `text-trim`: Trim whitespace from both ends

## whitespace only
- `text-is-blank`: Check whether a string is empty or only spaces

## widen
- `num-int-to-float`: Store a whole number as a Float

## widening
- `num-int-float-mix`: Multiply an Int by a Float

## width
- `text-pad-left`: Pad a string on the left to a width (padStart)
- `text-zero-pad-number`: Format a number with leading zeros

## wildcard import
- `module-include-all`: Bring every function of a module into scope

## windows path
- `text-escapes`: Put quotes, tabs, backslashes or a dollar sign in a string

## winner
- `map-max-value`: Find the key with the largest value
- `recipe-vote-tally`: Tally votes and find the winner, ties included

## with
- `record-nested`: Update a field inside a nested record
- `record-with`: Change one field of a record (copy with a change)

## with statement
- `error-defer`: Make sure cleanup runs on every exit with defer

## withindex
- `loop-with-index`: Loop over a list with the index of each element

## without
- `set-difference`: Remove from a set the values another set holds

## withtimeout
- `async-timeout`: Give up on a slow async call after a timeout

## word count
- `class-map-field`: Count things in a map held by an object
- `map-counter`: Count occurrences with a map
- `recipe-word-frequency`: Count how often each word appears in a text
- `text-word-count`: Count the words in a sentence

## word frequency
- `recipe-word-frequency`: Count how often each word appears in a text

## words
- `text-word-count`: Count the words in a sentence

## work list
- `loop-growing-list`: Loop over a list that grows during the loop (work list)

## worker
- `std-workers-channel`: Send values from a worker thread over a WorkerChannel
- `std-workers-join-blocking`: Wait for a worker from top-level code
- `std-workers-spawn-join`: Run a function on another thread and wait for its result

## worker result
- `std-parallel-immutable-results`: Return values a worker can hand back

## workerchannel
- `std-workers-channel`: Send values from a worker thread over a WorkerChannel

## workers
- `async-pool-for`: Run a loop's iterations on a pool of workers

## worklist
- `loop-growing-list`: Loop over a list that grows during the loop (work list)

## wrap
- `num-byte-overflow`: Add to a Byte (UInt8) past 255

## wrap around
- `num-modulo-negative`: Wrap a negative number into a range (positive modulo)
- `num-overflow`: Detect integer overflow

## wrap exception
- `error-throw-to-result`: Turn a thrown error into a Result

## x != x
- `num-nan`: Check whether a Float is NaN
- `std-math-isnan`: Check whether a computation gave NaN

## xs[-1]
- `list-negative-index`: Read and write the last element of a list

## xs[-n:]
- `list-last-n`: Take the last n elements of a list

## xs[:n]
- `list-take-first-n`: Take the first n elements, even when the list is shorter

## xs[a:b]
- `list-slice`: Take part of a list (slice)

## yield
Listed under futureKeywords in Editors/Language/froglet-language.json.
- `std-streams-generate`: Produce a stream from an async function with generate and push

## zero pad
- `text-zero-pad-number`: Format a number with leading zeros

## zerodivisionerror
- `error-runtime-errors`: Catch built-in run-time errors (index, division by zero)
- `num-division-by-zero`: Divide without crashing when the divisor is zero

## zfill
- `text-zero-pad-number`: Format a number with leading zeros

## zip
- `loop-two-lists`: Loop over two lists together
- `map-from-two-lists`: Build a map from a list of keys and a list of values

## zip to map
- `map-from-two-lists`: Build a map from a list of keys and a list of values

## zip()
- `loop-two-lists`: Loop over two lists together

## {**a
- `map-merge`: Merge two maps, the second one winning

## {:
- `text-thousands-separator`: Format a number with thousands separators

## {}
- `map-is-empty`: Check whether a map is empty

## |
- `set-union-intersection`: Compute the union and intersection of two sets

## ||
- `null-default`: Use a default value when a value is null

## }
- `text-thousands-separator`: Format a number with thousands separators
