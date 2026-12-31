"""What a page and a shared table hold. Nothing that can be computed is kept: no offset, size, count, padding, jump distance or function address.
Code addresses are references to Ins objects, so inserting an instruction moves everything that points past it."""
from dataclasses import dataclass, field
MAGIC, REVISION, NONE = b'UIB\x1a', 0x50c, 0xffffffff
KIND = {1: 'UI', 2: 'Class', 3: 'Effect', 4: 'DataType', 5: 'DataQuery', 6: 'Enum', 7: 'AccessiblePeer', 9: 'ScreenRules', 10: 'Constants'}
# operand letters: T type, K constructor, S symbol, P property, M method, C constant (u16); n args count + drop bit, o operator, b flag (u8); J code target; L listener; G listener slot/count (u16)
OPS = {1: ('ConstructObject', 'T'), 2: ('ConstructObjectIndirect', 'T'), 3: ('ConstructObjectParam', 'TKn'), 4: ('ConstructFromString', 'TC'),
       6: ('InitializeInstance', 'T'), 7: ('InitializeInstanceIndirect', ''), 8: ('LookupSymbol', 'S'), 9: ('WriteSymbol', 'S'), 10: ('WriteSymbolPeek', 'S'),
       11: ('StoreSymbol', 'S'), 12: ('PropertyInitialize', 'P'), 13: ('PropertyInitializeIndirect', 'P'), 14: ('PropertyListAdd', 'P'),
       15: ('PropertyDictionaryAdd', 'PC'), 16: ('PropertyAssign', 'P'), 17: ('PropertyAssignPeek', 'P'), 18: ('PropertyAssignStatic', 'P'), 19: ('PropertyAssignStaticPeek', 'P'),
       20: ('PropertyGet', 'P'), 21: ('PropertyGetPeek', 'P'), 22: ('PropertyGetStatic', 'P'), 23: ('InitializeSymbolFromInput', 'TSC'), 24: ('MethodInvoke', 'Mn'),
       25: ('MethodInvokePeek', 'Mn'), 26: ('MethodInvokeStatic', 'Mn'), 27: ('MethodInvokePushLastParam', 'Mn'), 28: ('MethodInvokeStaticPushLastParam', 'Mn'),
       29: ('PushMethodDelegate', 'M'), 30: ('VerifyTypeCast', 'T'), 31: ('ConvertType', 'TT'), 32: ('Operation', 'To'), 33: ('IsCheck', 'T'), 34: ('As', 'T'),
       35: ('TypeOf', 'T'), 36: ('PushNull', ''), 37: ('PushConstant', 'C'), 38: ('PushThis', ''), 39: ('DiscardValue', ''), 40: ('ReturnValue', ''), 41: ('ReturnVoid', ''),
       42: ('JumpIfFalse', 'J'), 43: ('JumpIfTrue', 'J'), 44: ('JumpIfFalsePeek', 'J'), 45: ('JumpIfTruePeek', 'J'), 46: ('JumpIfSymbolReady', 'SJ'),
       47: ('JumpIfNullPeek', 'J'), 48: ('Jump', 'J'), 49: ('ConstructListenerStorage', 'G'), 50: ('Listen', 'L'), 51: ('ResetListeners', 'GG'), 52: ('DestructiveListen', 'L'),
       54: ('FireAutomationEvent', 'C'), 55: ('SetElementSymbol', 'S'), 56: ('JumpIfTraceOff', 'bJ'), 58: ('TraceMessage', ''), 59: ('LookupSymbolProperty', 'TY'),
       60: ('WriteSymbolProperty', 'TY'), 61: ('StepSymbol', 'TSo')}
OPCODE = {v[0]: k for k, v in OPS.items()}
# built-in types whose value layout is proven by the engine's decoders and by every use seen
BUILTIN = {5: 'AnchorEdge', 108: 'Font', 160: 'PointF', 172: 'Rectangle', 17: 'Boolean', 32: 'Class', 37: 'Color', 121: 'Inset', 122: 'Int32', 127: 'Interpolation', 142: 'Point', 199: 'Single', 200: 'Size', 209: 'String', 233: 'Vector2', 234: 'Vector3'}
VALUE = {108: '<IfI', 160: '<2f', 172: '<4f', 17: '<B', 22: '<B', 173: '<B', 131: '<BB', 5: '<IfI', 37: '<I', 63: '<d', 121: '<4i', 122: '<i', 123: '<q', 142: '<2f', 152: '<4f', 177: '<4fB', 199: '<f', 200: '<2i', 233: '<2f', 234: '<3f'}
INTERPOLATION = {0: '', 1: '<f', 2: '<f', 3: '<f', 4: '', 7: '<4f', 8: '<2f', 9: '<2f'}

@dataclass(eq=False)
class Ins:
    """One instruction. args follow OPS; a J argument is the target Ins (or END); an L argument is a Listener. at = offset when read or last assembled."""
    op: str
    args: list = field(default_factory=list)
    at: int = -1
END = Ins('<end of code>')
@dataclass(eq=False)
class Listener:
    slot: int; kind: int; member: int; handler: object; depth: int; refresh: object = None; of: int = None; has_refresh: bool = False   # kind 0 property, 1 event, 2 symbol of this class, 3 symbol `member` of the class of type `of` (uixn 0x29396)
@dataclass(eq=False)
class Method:
    name: int; code: object; depth: int; ident: int; ret: int = None; params: list = None; param_names: list = None; owner: int = None; marks: list = None; bit4: bool = False; shown_as_itself: bool = False; shown_as: list = None
@dataclass(eq=False)
class Property:
    name: int; b1: int; b2: int; required_text: int = None; b4: int = 0; limits: tuple = None; type: int = 0; ident: tuple = (0, 0); overrides: int = None; default: object = None; b5: int = None; convert: int = None
@dataclass(eq=False)
class ClassRecord:
    kind: int; flag: int; depth: int; base: tuple; init: list; defaults: list; evaluate: list; final: list; notify: list; refresh: list; listeners: int
    symbols: list; members: list; slots: int; ui: dict; flags: tuple; effect: dict; peer: tuple; query: tuple; properties: list; listened: list; methods: list; virtuals: list; exported: list; overrides: list
@dataclass(eq=False)
class EnumRecord: flag: int; tag: int; values: list; kind: int = 6
@dataclass(eq=False)
class RulesRecord: rules: list; kind: int = 9
@dataclass(eq=False)
class ConstantsRecord: ruleset: int; wide: bool; types: list; names: list; values: list; sets: list; keys: list; kind: int = 10
@dataclass(eq=False)
class EffectNode:
    """One operation of an effect: 1 colour, 2 image, 3 blend of two inputs (colour operation, alpha operation), 5 filter of one input. attrs = (operation, type, values)."""
    kind: int; choices: list; attrs: list; inputs: list
@dataclass(eq=False)
class Page:
    name: str; table: bytes; line_index: int; deps: list; exports: list; aliases: list; records: list; code: list; raw: bytes = b''; coverage: dict = None
@dataclass(eq=False)
class Table:
    deps: list; types: list; ids: list; ctors: list; props: list; methods: list; events: list; hashes: list; consts: list; strings: list; lines: list; raw: bytes = b''; coverage: dict = None; listed: list = field(default_factory=list)

# (values needed on the stack, change in depth). The changes fit 34 662 of 34 667 paths; three of them and all the needs come from what the
# instruction does and from the 952 real pages, which the validator accepts. Calls also take their arguments.
# PropertyInitialize and PropertyListAdd need only the value: with nothing below it, the object is the class itself.
STACK = {'ConstructObject': (0, 1), 'ConstructObjectIndirect': (1, 0), 'ConstructObjectParam': (0, 1), 'ConstructFromString': (0, 1), 'InitializeInstance': (1, 0), 'InitializeInstanceIndirect': (2, -1), 'LookupSymbol': (0, 1),
         'WriteSymbol': (1, -1), 'WriteSymbolPeek': (1, 0), 'StoreSymbol': (1, -1), 'PropertyInitialize': (1, -1), 'PropertyInitializeIndirect': (2, -2), 'PropertyListAdd': (1, -1), 'PropertyDictionaryAdd': (1, -1),
         'PropertyAssign': (2, -2), 'PropertyAssignPeek': (2, -1), 'PropertyAssignStatic': (1, -1), 'PropertyAssignStaticPeek': (1, 0), 'PropertyGet': (1, 0), 'PropertyGetPeek': (1, 1), 'PropertyGetStatic': (0, 1), 'InitializeSymbolFromInput': (0, 0),
         'MethodInvoke': (1, 0), 'MethodInvokePeek': (1, 1), 'MethodInvokeStatic': (0, 1), 'MethodInvokePushLastParam': (1, 1), 'MethodInvokeStaticPushLastParam': (0, 2), 'PushMethodDelegate': (0, 1), 'VerifyTypeCast': (1, 0), 'ConvertType': (1, 0),
         'IsCheck': (1, 0), 'As': (1, 0), 'TypeOf': (0, 1), 'PushNull': (0, 1), 'PushConstant': (0, 1), 'PushThis': (0, 1), 'DiscardValue': (1, -1), 'ReturnValue': (1, -1), 'ReturnVoid': (0, 0), 'JumpIfFalse': (1, -1), 'JumpIfTrue': (1, -1),
         'JumpIfFalsePeek': (1, 0), 'JumpIfTruePeek': (1, 0), 'JumpIfSymbolReady': (0, 0), 'JumpIfNullPeek': (1, 0), 'Jump': (0, 0), 'ConstructListenerStorage': (0, 0), 'Listen': (1, -1), 'ResetListeners': (0, 0), 'DestructiveListen': (1, 0),
         'FireAutomationEvent': (0, 0), 'SetElementSymbol': (1, 0), 'JumpIfTraceOff': (0, 0), 'TraceMessage': (1, -1), 'LookupSymbolProperty': (1, 0), 'WriteSymbolProperty': (2, -1), 'StepSymbol': (0, 1)}
def stack(x):
    """(needed, change) of one instruction."""
    n, d = STACK.get(x.op, (0, 0))
    if x.op.startswith('MethodInvoke'): k = x.args[1] & 127; return n + k, d - k - (x.args[1] >> 7)
    if x.op == 'ConstructObjectParam': k = x.args[2] & 127; return k, 1 - k
    if x.op == 'Operation': return (1, 0) if x.args[1] >= 15 else (2, -1)
    if x.op == 'Listen' and x.args[0].kind == 2: return 0, 0
    return n, d
