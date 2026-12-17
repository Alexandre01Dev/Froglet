# Document

Module: `std.dom`.
Sources: Tools/Ccmel/host-surface.txt (type and member lines of Document).

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun getElementById(id: String): Element?`
- `fun querySelector(selectors: String): Element?`
- `fun querySelectorAll(selectors: String): List<Element>`
- `fun createElement(tagName: String): Element`
- `fun createTextNode(data: String): Text`
- `fun createDocumentFragment(): DocumentFragment`
- `property body: Element`: Read-only.
- `property documentElement: Element`: Read-only.
- `property title: String`
- `property activeElement: Element?`: Read-only.
- `fun addEventListener(type: String, listener: Any): Void`
- `fun removeEventListener(type: String, listener: Any): Void`

No verified example names this type.
