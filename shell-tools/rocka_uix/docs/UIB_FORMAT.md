# Shared table format

The code is the description: `reader.read_table`, `assembler.build_table`, `assembler.link_lines` (keeps the line records in step with edited pages).

Pages hold indexes into the table: append to its lists, never reorder them.
