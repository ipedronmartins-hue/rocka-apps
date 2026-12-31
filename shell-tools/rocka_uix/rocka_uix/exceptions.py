class UixError(ValueError): """Base of every error raised by this package."""
class FormatError(UixError): """The bytes do not follow the known format."""
class AssembleError(UixError): """The model cannot be written."""
class ValidationError(UixError):
    """The page is readable but wrong. .problems holds every reason."""
    def __init__(s, problems): s.problems = list(problems); super().__init__('; '.join(s.problems[:8]))
