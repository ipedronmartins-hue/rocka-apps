# Class record

Reader: `reader.record`. Engine: uixn.dll 0x9eaf4. The order of the fields is the order in which that code reads them.

## How a function finds its class

`disassembler.owners(page)` starts from every code address held by a record: the three init functions, initial values, initial and final evaluate, notify lists, refresh, named contents, effect lists, methods, virtuals, exported and overriding methods. Handlers of the listeners found in those functions belong to the same class. No distance in the file is used. Result on the lab copies: 33 009 of 33 009 functions owned.

## Computed by the assembler

Offsets, sizes, counts, padding, jump targets, method addresses and their bit 0, listener count, `ConstructListenerStorage` operand, notify start indexes, method flags except bit 4.

## Kept as given

Slots, length of the defaults and notify lists, dependency map, identity hashes: they cannot be worked out from the rest of the page.
