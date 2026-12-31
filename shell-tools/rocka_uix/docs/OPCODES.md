# Opcodes

Generated from `rocka_uix/models.py`. Dispatch tables in uixn.dll: RVA 0x25c66 and 0x2abfe, index = opcode - 1. "Needs" and "change" are stack values; calls also take their arguments. The changes fit 34 662 of 34 667 paths taken from part of the DLLs (5 paths contradict them, cause not settled). VERY LIKELY, not confirmed: every "needs", and the changes of InitializeInstanceIndirect, ResetListeners and TraceMessage, which that fit leaves free (JumpIfTrue, Listen and ConstructObjectIndirect depend on them). The validator uses this table and accepts all 952 real pages.

| Op | Name | Operands | Needs | Change |
|---|---|---|---|---|
| `0x01` | ConstructObject | type u16 | 0 | 1 |
| `0x02` | ConstructObjectIndirect | type u16 | 1 | 0 |
| `0x03` | ConstructObjectParam | type u16, constructor u16, argument count u8 (bit 7: drop the result) | 0 | 1 |
| `0x04` | ConstructFromString | type u16, constant u16 | 0 | 1 |
| `0x06` | InitializeInstance | type u16 | 1 | 0 |
| `0x07` | InitializeInstanceIndirect | none | 2 | -1 |
| `0x08` | LookupSymbol | symbol u16 | 0 | 1 |
| `0x09` | WriteSymbol | symbol u16 | 1 | -1 |
| `0x0a` | WriteSymbolPeek | symbol u16 | 1 | 0 |
| `0x0b` | StoreSymbol | symbol u16 | 1 | -1 |
| `0x0c` | PropertyInitialize | property u16 | 1 | -1 |
| `0x0d` | PropertyInitializeIndirect | property u16 | 2 | -2 |
| `0x0e` | PropertyListAdd | property u16 | 1 | -1 |
| `0x0f` | PropertyDictionaryAdd | property u16, constant u16 | 1 | -1 |
| `0x10` | PropertyAssign | property u16 | 2 | -2 |
| `0x11` | PropertyAssignPeek | property u16 | 2 | -1 |
| `0x12` | PropertyAssignStatic | property u16 | 1 | -1 |
| `0x13` | PropertyAssignStaticPeek | property u16 | 1 | 0 |
| `0x14` | PropertyGet | property u16 | 1 | 0 |
| `0x15` | PropertyGetPeek | property u16 | 1 | 1 |
| `0x16` | PropertyGetStatic | property u16 | 0 | 1 |
| `0x17` | InitializeSymbolFromInput | type u16, symbol u16, constant u16 | 0 | 0 |
| `0x18` | MethodInvoke | method u16, argument count u8 (bit 7: drop the result) | 1 | 0 |
| `0x19` | MethodInvokePeek | method u16, argument count u8 (bit 7: drop the result) | 1 | 1 |
| `0x1a` | MethodInvokeStatic | method u16, argument count u8 (bit 7: drop the result) | 0 | 1 |
| `0x1b` | MethodInvokePushLastParam | method u16, argument count u8 (bit 7: drop the result) | 1 | 1 |
| `0x1c` | MethodInvokeStaticPushLastParam | method u16, argument count u8 (bit 7: drop the result) | 0 | 2 |
| `0x1d` | PushMethodDelegate | method u16 | 0 | 1 |
| `0x1e` | VerifyTypeCast | type u16 | 1 | 0 |
| `0x1f` | ConvertType | type u16, type u16 | 1 | 0 |
| `0x20` | Operation | type u16, operation u8 | ? | ? |
| `0x21` | IsCheck | type u16 | 1 | 0 |
| `0x22` | As | type u16 | 1 | 0 |
| `0x23` | TypeOf | type u16 | 0 | 1 |
| `0x24` | PushNull | none | 0 | 1 |
| `0x25` | PushConstant | constant u16 | 0 | 1 |
| `0x26` | PushThis | none | 0 | 1 |
| `0x27` | DiscardValue | none | 1 | -1 |
| `0x28` | ReturnValue | none | 1 | -1 |
| `0x29` | ReturnVoid | none | 0 | 0 |
| `0x2a` | JumpIfFalse | code offset u32 | 1 | -1 |
| `0x2b` | JumpIfTrue | code offset u32 | 1 | -1 |
| `0x2c` | JumpIfFalsePeek | code offset u32 | 1 | 0 |
| `0x2d` | JumpIfTruePeek | code offset u32 | 1 | 0 |
| `0x2e` | JumpIfSymbolReady | symbol u16, code offset u32 | 0 | 0 |
| `0x2f` | JumpIfNullPeek | code offset u32 | 1 | 0 |
| `0x30` | Jump | code offset u32 | 0 | 0 |
| `0x31` | ConstructListenerStorage | listener slot or count u16 | 0 | 0 |
| `0x32` | Listen | listener | 1 | -1 |
| `0x33` | ResetListeners | listener slot or count u16, listener slot or count u16 | 0 | 0 |
| `0x34` | DestructiveListen | listener | 1 | 0 |
| `0x36` | FireAutomationEvent | constant u16 | 0 | 0 |
| `0x37` | SetElementSymbol | symbol u16 | 1 | 0 |
| `0x38` | JumpIfTraceOff | flag u8, code offset u32 | 0 | 0 |
| `0x3a` | TraceMessage | none | 1 | -1 |
| `0x3b` | LookupSymbolProperty | type u16, symbol of that type u16 | 1 | 0 |
| `0x3c` | WriteSymbolProperty | type u16, symbol of that type u16 | 2 | -1 |
| `0x3d` | StepSymbol | type u16, symbol u16, operation u8 | 0 | 1 |

`0x05`, `0x35` and `0x39` exist in the engine and appear in none of the 952 pages. 0x05 is ConstructFromBinary (type, then a value in the format of the type); the other two take one u32 of unknown meaning. The reader refuses all three.

## Listener

`Listen` (0x32): u16 slot, u8 kind, u16 member, u32 handler; kind 3 adds a u16 type. `DestructiveListen` (0x34) has a second address, the refresh function, before that. Kinds: 0 property, 1 event, 2 symbol of the same class (never used), 3 symbol number `member` of the class of that type (engine 0x29396; 374 of 374 real cases). Handler and refresh use the method address form.

## Operation codes

1 `+`, 2 `-`, 3 `*`, 4 `/`, 5 `%`, 6 `&&`, 7 `||`, 8 `==`, 9 `!=`, 10 `<`, 11 `>`, 12 `<=`, 13 `>=`, 14 `is`, 15 `!`, 16 `neg`, 17 `++`, 18 `--`
