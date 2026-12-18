# Element

Module: `std.dom`.
Supertypes: `Node`.
Sources: Tools/Ccmel/host-surface.txt (type and member lines of Element).

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `property textContent: String`
- `property id: String`
- `property className: String`
- `property tagName: String`: Read-only.
- `fun getAttribute(name: String): String?`
- `fun setAttribute(name: String, value: String): Void`
- `fun removeAttribute(name: String): Void`
- `fun hasAttribute(name: String): Bool`
- `fun toggleAttribute(name: String, force?: Bool): Bool`
- `property classList: DOMTokenList`: Read-only.
- `property style: CSSStyleDeclaration`: Read-only.
- `fun append(node: Any): Void`
- `fun appendChild(node: Node): Node`
- `fun prepend(node: Any): Void`
- `fun remove(): Void`
- `fun replaceChildren(): Void`
- `fun insertBefore(node: Node, child: Node?): Node`
- `fun replaceWith(node: Node): Void`
- `fun before(node: Node): Void`
- `fun after(node: Node): Void`
- `fun querySelector(selectors: String): Element?`
- `fun querySelectorAll(selectors: String): List<Element>`
- `fun closest(selectors: String): Element?`
- `fun matches(selectors: String): Bool`
- `property parentElement: Element?`: Read-only.
- `property children: List<Element>`: Read-only.
- `property firstElementChild: Element?`: Read-only.
- `property lastElementChild: Element?`: Read-only.
- `property nextElementSibling: Element?`: Read-only.
- `property previousElementSibling: Element?`: Read-only.
- `property childElementCount: Int`: Read-only.
- `fun cloneNode(deep: Bool): Element`
- `property content: DocumentFragment`: Read-only.
- `property dataset: DOMStringMap`: Read-only.
- `property value: String`
- `property checked: Bool`
- `property disabled: Bool`
- `property hidden: Bool`
- `fun focus(): Void`
- `fun blur(): Void`
- `fun scrollIntoView(): Void`
- `property scrollTop: Int`
- `property scrollLeft: Int`
- `property clientWidth: Int`: Read-only.
- `property clientHeight: Int`: Read-only.
- `property offsetLeft: Int`: Read-only.
- `property offsetTop: Int`: Read-only.
- `property offsetWidth: Int`: Read-only.
- `property offsetHeight: Int`: Read-only.
- `fun getBoundingClientRect(): DOMRect`
- `fun addEventListener(type: String, listener: Any): Void`
- `fun removeEventListener(type: String, listener: Any): Void`

No verified example names this type.
