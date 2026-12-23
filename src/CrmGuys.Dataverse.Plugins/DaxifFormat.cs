// the tuples of Daxif's registration format; the comments name their items

// class, stage, message, table
global using StepConfig = System.Tuple<string, int, string, string>;

// deployment, mode, name, order, filter columns, user
global using ExtendedStepConfig = System.Tuple<int, int, string?, int, string?, string>;

// name, alias, type, columns
global using ImageConfig = System.Tuple<string, string, int, string?>;

// name, is function, enabled for workflow, allowed step type, binding type, bound table
global using MainConfig = System.Tuple<string, bool, int, int, int, string?>;

// class, owner, owner type, is customizable, is private, privilege, description
global using ExtendedConfig = System.Tuple<string, string?, string?, bool, bool, string?, string?>;

// name, unique name, display name, is customizable, is optional, table, type
global using RequestParameterConfig = System.Tuple<string, string, string, bool, bool, string?, int>;

// name, unique name, display name, is customizable, table, type
global using ResponsePropertyConfig = System.Tuple<string, string, string, bool, string?, int>;
