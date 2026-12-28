// a small part of what dv typescript generate writes
declare const enum LCID {
  English = 1033,
}
type WebResourceImage = undefined;
declare const enum account_industrycode {
  Retail = 1,
}
declare namespace XDT {
  interface Account_Fixed extends WebEntity_Fixed {
    accountid: string;
  }
  interface WebEntity_Fixed {
    "@odata.etag": string;
  }
  interface Account_Select {
    name: WebAttribute<Account_Select, { name: string | null }, {}>;
    industrycode: WebAttribute<Account_Select, { industrycode: account_industrycode | null }, { industrycode_formatted?: string }>;
  }
  interface Account_Filter {
    name: string;
    industrycode: account_industrycode;
  }
  interface Account_Expand {}
  interface Account_Result {}
  interface Account_FormattedResult {}
}
interface WebEntitiesRetrieve {
  accounts: WebMappingRetrieve<XDT.Account_Select, XDT.Account_Expand, XDT.Account_Filter, XDT.Account_Fixed, XDT.Account_Result, XDT.Account_FormattedResult>;
}
declare namespace Form.account.Main {
  namespace Information {
    interface Attributes extends Xrm.AttributeCollectionBase {}
    interface Controls extends Xrm.ControlCollectionBase {}
    interface QuickViewForms extends Xrm.QuickViewFormCollectionBase {}
    interface Tabs extends Xrm.TabCollectionBase {}
  }
  interface Information extends Xrm.PageBase<Information.Attributes, Information.Tabs, Information.Controls, Information.QuickViewForms> {
    getAttribute(attributeName: "name"): Xrm.Attribute<string>;
    getAttribute(attributeName: string): undefined;
    getControl(controlName: "name"): Xrm.StringControl;
    getControl(controlName: string): undefined;
  }
}
