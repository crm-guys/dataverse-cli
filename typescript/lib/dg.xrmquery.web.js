/*! XrmQuery of XrmDefinitelyTyped 6.6.1, for Web API 9.2. Copyright (c) 2017 Delegate A/S, MIT License: https://github.com/crm-guys/dataverse-cli/blob/main/THIRD-PARTY-NOTICES.md */
"use strict";
(() => {
  // src/xrmquery.ts
  var XrmQuery;
  ((XrmQuery2) => {
    function retrieve(entityPicker, id) {
      return XQW.RetrieveRecord.Get(entityPicker, id);
    }
    XrmQuery2.retrieve = retrieve;
    function retrieveMultiple(entityPicker) {
      return XQW.RetrieveMultipleRecords.Get(entityPicker);
    }
    XrmQuery2.retrieveMultiple = retrieveMultiple;
    function retrieveRelated(entityPicker, id, relatedPicker) {
      return XQW.RetrieveRecord.Related(entityPicker, id, relatedPicker);
    }
    XrmQuery2.retrieveRelated = retrieveRelated;
    function retrieveRelatedMultiple(entityPicker, id, relatedPicker) {
      return XQW.RetrieveMultipleRecords.Related(entityPicker, id, relatedPicker);
    }
    XrmQuery2.retrieveRelatedMultiple = retrieveRelatedMultiple;
    function create(entityPicker, record) {
      return new XQW.CreateRecord(entityPicker, record);
    }
    XrmQuery2.create = create;
    function update(entityPicker, id, record) {
      return new XQW.UpdateRecord(entityPicker, id, record);
    }
    XrmQuery2.update = update;
    function associateSingle(entityPicker, id, entityTargetPicker, targetId, relationPicker) {
      return new XQW.AssociateRecordSingle(entityPicker, id, entityTargetPicker, targetId, relationPicker);
    }
    XrmQuery2.associateSingle = associateSingle;
    function associateCollection(entityPicker, id, entityTargetPicker, targetId, relationPicker) {
      return new XQW.AssociateRecordCollection(entityPicker, id, entityTargetPicker, targetId, relationPicker);
    }
    XrmQuery2.associateCollection = associateCollection;
    function disassociateSingle(entityPicker, id, relationPicker) {
      return XQW.DisassociateRecord.Single(entityPicker, id, relationPicker);
    }
    XrmQuery2.disassociateSingle = disassociateSingle;
    function disassociateCollection(entityPicker, id, relationPicker, targetId) {
      return XQW.DisassociateRecord.Collection(entityPicker, id, relationPicker, targetId);
    }
    XrmQuery2.disassociateCollection = disassociateCollection;
    function deleteRecord(entityPicker, id) {
      return new XQW.DeleteRecord(entityPicker, id);
    }
    XrmQuery2.deleteRecord = deleteRecord;
    function setApiUrl(url) {
      XQW.ApiUrl = url;
    }
    XrmQuery2.setApiUrl = setApiUrl;
    function request(type, url, data, successCb, errorCb = () => {
    }, preSend, sync = false) {
      const req = new XMLHttpRequest();
      req.open(type, url, !sync);
      req.setRequestHeader("Accept", "application/json");
      req.setRequestHeader("Content-Type", "application/json; charset=utf-8");
      req.setRequestHeader("OData-MaxVersion", "4.0");
      req.setRequestHeader("OData-Version", "4.0");
      if (preSend) preSend(req);
      req.onreadystatechange = function() {
        if (this.readyState === 4) {
          req.onreadystatechange = null;
          if (this.status === 200 || this.status === 204) successCb(this);
          else errorCb(new Error(this.response));
        }
      };
      req.send(data);
    }
    XrmQuery2.request = request;
    function sendRequest(type, queryString, data, successCb, errorCb, configure, sync) {
      request(type, encodeSpaces(XQW.getApiUrl() + queryString), data, successCb, errorCb, configure, sync);
    }
    XrmQuery2.sendRequest = sendRequest;
    function promiseRequest(type, queryString, data, configure) {
      return XQW.promisifyCallback((success, error) => sendRequest(type, queryString, data, success, error, configure));
    }
    XrmQuery2.promiseRequest = promiseRequest;
    function encodeSpaces(str) {
      return str.replace(/ /g, "%20");
    }
  })(XrmQuery || (XrmQuery = {}));
  var Filter;
  ((Filter2) => {
    function equals(v1, v2) {
      return comp(v1, "eq", v2);
    }
    Filter2.equals = equals;
    function notEquals(v1, v2) {
      return comp(v1, "ne", v2);
    }
    Filter2.notEquals = notEquals;
    function greaterThan(v1, v2) {
      return comp(v1, "gt", v2);
    }
    Filter2.greaterThan = greaterThan;
    function greaterThanOrEqual(v1, v2) {
      return comp(v1, "ge", v2);
    }
    Filter2.greaterThanOrEqual = greaterThanOrEqual;
    function lessThan(v1, v2) {
      return comp(v1, "lt", v2);
    }
    Filter2.lessThan = lessThan;
    function lessThanOrEqual(v1, v2) {
      return comp(v1, "le", v2);
    }
    Filter2.lessThanOrEqual = lessThanOrEqual;
    function and(f1, f2) {
      return biFilter(f1, "and", f2);
    }
    Filter2.and = and;
    function or(f1, f2) {
      return biFilter(f1, "or", f2);
    }
    Filter2.or = or;
    function not(f1) {
      return "not " + f1;
    }
    Filter2.not = not;
    function ands(fs) {
      return nestedFilter(fs, "and");
    }
    Filter2.ands = ands;
    function ors(fs) {
      return nestedFilter(fs, "or");
    }
    Filter2.ors = ors;
    function startsWith(val, prefix) {
      return dataFunc("startswith", val, prefix);
    }
    Filter2.startsWith = startsWith;
    function contains(val, needle) {
      return dataFunc("contains", val, needle);
    }
    Filter2.contains = contains;
    function endsWith(val, suffix) {
      return dataFunc("endswith", val, suffix);
    }
    Filter2.endsWith = endsWith;
    function makeGuid(id) {
      return XQW.makeTag(XQW.stripGUID(id));
    }
    Filter2.makeGuid = makeGuid;
    function getVal(v) {
      if (v === void 0 || v === null) return "null";
      if (typeof v === "string") return `'${encodeSpecialCharacters(v)}'`;
      if (v instanceof Date) return encodeSpecialCharacters(v.toISOString());
      return encodeSpecialCharacters(v.toString());
    }
    function comp(val1, op, val2) {
      return `${getVal(val1)} ${op} ${getVal(val2)}`;
    }
    function dataFunc(funcName, val1, val2) {
      return `${funcName}(${getVal(val1)}, ${getVal(val2)})`;
    }
    function biFilter(f1, conj, f2) {
      return `(${f1} ${conj} ${f2})`;
    }
    function nestedFilter(fs, conj) {
      const last = fs.pop();
      if (last === void 0) {
        return "";
      }
      return fs.reduceRight((acc, c) => biFilter(c, conj, acc), last);
    }
    function encodeSpecialCharacters(queryString) {
      return encodeURI(queryString).replace(/'/g, "''").replace(/\+/g, "%2B").replace(/\//g, "%2F").replace(/\?/g, "%3F").replace(/#/g, "%23").replace(/&/g, "%26");
    }
  })(Filter || (Filter = {}));
  var XQW;
  ((XQW2) => {
    const FORMATTED_VALUE_ID = "OData.Community.Display.V1.FormattedValue";
    const FORMATTED_VALUE_SUFFIX = "@" + FORMATTED_VALUE_ID;
    const FORMATTED_VALUES_HEADER = { type: "Prefer", value: `odata.include-annotations="${FORMATTED_VALUE_ID}"` };
    const LOOKUP_LOGICALNAME_ID = "Microsoft.Dynamics.CRM.lookuplogicalname";
    const LOOKUP_LOGICALNAME_SUFFIX = "@" + LOOKUP_LOGICALNAME_ID;
    const LOOKUP_NAVIGATIONPROPERTY_ID = "Microsoft.Dynamics.CRM.associatednavigationproperty";
    const LOOKUP_NAVIGATIONPROPERTY_SUFFIX = "@" + LOOKUP_NAVIGATIONPROPERTY_ID;
    const INCLUDE_ANNOTATIONS_HEADER = { type: "Prefer", value: `odata.include-annotations="*"` };
    const BIND_ID = "_bind$";
    const ID_ID = "_id$";
    const GUID_ENDING = "_guid";
    const FORMATTED_ENDING = "_formatted";
    const LOOKUP_LOGICALNAME_ENDING = "_lookuplogicalname";
    const LOOKUP_NAVIGATIONPROPERTY_ENDING = "_navigationproperty";
    const NEXT_LINK_ID = "@odata.nextLink";
    const MaxPageSizeHeader = (size) => ({ type: "Prefer", value: `odata.maxpagesize=${size}` });
    function makeTag(name) {
      return { __str: name, toString: function() {
        return this.__str;
      } };
    }
    XQW2.makeTag = makeTag;
    function endsWith(str, suffix) {
      return str.slice(-suffix.length) === suffix;
    }
    function beginsWith(str, prefix) {
      return str.substring(0, prefix.length) === prefix;
    }
    const datePattern = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}/;
    function reviver(name, value) {
      if (datePattern.test(value)) return new Date(value);
      let newName = name;
      const formatted = endsWith(newName, FORMATTED_VALUE_SUFFIX);
      const lookupLogicalName = endsWith(newName, LOOKUP_LOGICALNAME_SUFFIX);
      const lookupNavProperty = endsWith(newName, LOOKUP_NAVIGATIONPROPERTY_SUFFIX);
      if (formatted) newName = newName.substring(0, newName.length - FORMATTED_VALUE_SUFFIX.length);
      else if (lookupLogicalName) newName = newName.substring(0, newName.length - LOOKUP_LOGICALNAME_SUFFIX.length);
      else if (lookupNavProperty) newName = newName.substring(0, newName.length - LOOKUP_NAVIGATIONPROPERTY_SUFFIX.length);
      if (beginsWith(newName, "_") && endsWith(newName, "_value")) {
        newName = newName.substring(1, newName.length - 6);
        if (formatted) newName += FORMATTED_ENDING;
        else if (lookupLogicalName) newName += LOOKUP_LOGICALNAME_ENDING;
        else if (lookupNavProperty) newName += LOOKUP_NAVIGATIONPROPERTY_ENDING;
        else newName += GUID_ENDING;
      } else {
        if (formatted) newName += FORMATTED_ENDING;
      }
      if (newName !== name) {
        this[newName] = value;
      } else {
        return value;
      }
    }
    function stripGUID(guid) {
      if (startsWith("{", guid) && endsWith(guid, "}")) return guid.substring(1, guid.length - 1);
      else return guid;
    }
    XQW2.stripGUID = stripGUID;
    function parseRetrievedData(req) {
      return JSON.parse(req.response, reviver);
    }
    function isStringArray(arr) {
      return arr.length > 0 && typeof arr[0] === "string";
    }
    function promisifyCallback(callbackFunc) {
      if (!Promise) throw new Error("Promises are not natively supported in this browser. Add a polyfill to use it.");
      return new Promise((resolve, reject) => {
        callbackFunc(resolve, reject);
      });
    }
    XQW2.promisifyCallback = promisifyCallback;
    const addHeadersToRequestObject = (headers) => (req) => {
      headers.forEach((header) => req.setRequestHeader(header.type, header.value));
    };
    class LinkHelper {
      constructor(toReturn, successCallback, errorCallback) {
        this.toReturn = toReturn;
        this.successCallback = successCallback;
        this.errorCallback = errorCallback;
        this.missingCallbacks = 0;
        this.isDoneSending = false;
        this.isDoingWork = false;
        this.callbackReceived = () => {
          this.missingCallbacks--;
          if (this.missingCallbacks === 0) {
            this.successCallback(this.toReturn);
          }
        };
      }
      followLink(linkUrl, expandKeys, additionalHeaders, valPlacer) {
        this.performingCallback();
        XrmQuery.request(
          "GET",
          linkUrl,
          null,
          (req) => {
            const resp = parseRetrievedData(req);
            PageLinkHelper.followLinks(resp, expandKeys, additionalHeaders, (vals) => {
              valPlacer(vals);
              this.callbackReceived();
            }, this.errorCallback);
          },
          (err) => {
            this.callbackReceived();
            this.errorCallback(err);
          },
          addHeadersToRequestObject(additionalHeaders)
        );
      }
      populateRecord(rec, expandKeys, additionalHeaders) {
        this.performingCallback();
        EntityLinkHelper.followLinks(rec, expandKeys, additionalHeaders, this.callbackReceived, this.errorCallback);
      }
      allSent() {
        if (!this.isDoingWork) return this.successCallback(this.toReturn);
        this.isDoneSending = true;
      }
      performingCallback() {
        this.missingCallbacks++;
        this.isDoingWork = true;
      }
    }
    class EntityLinkHelper extends LinkHelper {
      static followLinks(rec, expandKeys, additionalHeaders, successCallback, errorCallback) {
        if (expandKeys.length === 0) return successCallback(rec);
        if (isStringArray(expandKeys)) {
          expandKeys = expandKeys.map((k) => ({ arrKey: k, linkKey: k + NEXT_LINK_ID }));
        }
        return new EntityLinkHelper(rec, expandKeys, additionalHeaders, successCallback, errorCallback);
      }
      constructor(rec, expandKeys, additionalHeaders, successCallback, errorCallback) {
        super(rec, successCallback, errorCallback);
        expandKeys.forEach((exp) => {
          const linkUrl = rec[exp.linkKey];
          if (linkUrl) {
            delete rec[exp.linkKey];
            this.followLink(linkUrl, [], additionalHeaders, (vals) => {
              rec[exp.arrKey] = rec[exp.arrKey].concat(vals);
            });
          }
        });
        this.allSent();
      }
    }
    class PageLinkHelper extends LinkHelper {
      static followLinks(obj, expandKeys, additionalHeaders, successCallback, errorCallback) {
        if (!obj["@odata.nextLink"] && (obj.value.length === 0 || expandKeys.length === 0)) return successCallback(obj.value);
        if (expandKeys.length === 0) {
          return new PageLinkHelper(obj, [], additionalHeaders, successCallback, errorCallback);
        }
        if (isStringArray(expandKeys)) {
          expandKeys = expandKeys.map((k) => ({ arrKey: k, linkKey: k + NEXT_LINK_ID }));
        }
        if (obj.value.length === 0) {
          return new PageLinkHelper(obj, expandKeys, additionalHeaders, successCallback, errorCallback);
        } else {
          const firstRec = obj.value[0];
          const toKeep = expandKeys.filter((exp) => firstRec[exp.linkKey]);
          return new PageLinkHelper(obj, toKeep, additionalHeaders, successCallback, errorCallback);
        }
      }
      constructor(obj, expandKeys, additionalHeaders, successCallback, errorCallback) {
        super(obj.value, successCallback, errorCallback);
        const nextPage = obj["@odata.nextLink"];
        if (nextPage) {
          this.followLink(nextPage, expandKeys, additionalHeaders, (vals) => {
            this.toReturn = this.toReturn.concat(vals);
          });
        }
        if (expandKeys.length > 0) {
          obj.value.forEach((r) => this.populateRecord(r, expandKeys, additionalHeaders));
        }
        this.allSent();
      }
    }
    class Query {
      constructor(requestType) {
        this.requestType = requestType;
        this.additionalHeaders = [];
        this.getObjectToSend = () => null;
      }
      promise() {
        return promisifyCallback(this.execute.bind(this));
      }
      execute(successCallback, errorCallback = () => {
      }) {
        this.executeRaw(successCallback, errorCallback, true, false);
      }
      executeSync() {
        let ret = Error("Undefined behavior");
        this.executeRaw((x) => {
          ret = x;
        }, (err) => {
          ret = err;
        }, true, true);
        return ret;
      }
      executeRaw(successCallback, errorCallback = () => {
      }, parseResult = false, sync = false) {
        const successHandler = (req) => parseResult ? this.handleResponse(req, successCallback, errorCallback) : successCallback(req);
        return XrmQuery.sendRequest(this.requestType, this.getQueryString(), this.getObjectToSend(), successHandler, errorCallback, addHeadersToRequestObject(this.additionalHeaders), sync);
      }
    }
    XQW2.Query = Query;
    class RetrieveMultipleRecords extends Query {
      constructor(entitySetName, id, relatedNav) {
        super("GET");
        this.entitySetName = entitySetName;
        this.id = id;
        this.relatedNav = relatedNav;
        /**
         * @internal
         */
        this.specialQuery = void 0;
        /**
         * @internal
         */
        this.selects = [];
        /**
         * @internal
         */
        this.expands = [];
        /**
         * @internal
         */
        this.expandKeys = [];
        /**
         * @internal
         */
        this.ordering = [];
        /**
         * @internal
         */
        this.skipAmount = null;
        /**
         * @internal
         */
        this.topAmount = null;
        this.id = id !== void 0 ? stripGUID(id) : id;
      }
      static Get(entityPicker) {
        return new RetrieveMultipleRecords(taggedExec(entityPicker).toString());
      }
      static Related(entityPicker, id, relatedPicker) {
        return new RetrieveMultipleRecords(taggedExec(entityPicker).toString(), id, taggedExec(relatedPicker).toString());
      }
      handleResponse(req, successCallback, errorCallback) {
        PageLinkHelper.followLinks(parseRetrievedData(req), this.expandKeys, this.additionalHeaders, successCallback, errorCallback);
      }
      getFirst(successCallback, errorCallback) {
        this.top(1);
        this.execute((res) => successCallback(res && res.length > 0 ? res[0] : null), errorCallback);
      }
      promiseFirst() {
        return promisifyCallback((success, error) => this.getFirst((first) => success(first), error));
      }
      getQueryString() {
        let prefix = this.entitySetName;
        if (this.id && this.relatedNav) {
          prefix += `(${this.id})/${this.relatedNav}`;
        }
        if (this.specialQuery) return prefix + this.specialQuery;
        const options = [];
        if (!this.explicitQuery) {
          this.explicitQuery = {};
        }
        this.addOption(options, "select", this.selects);
        this.addOption(options, "expand", this.expands);
        this.addOption(options, "filter", this.filters);
        this.addOption(options, "orderby", this.ordering);
        this.addOption(options, "skip", this.skipAmount);
        this.addOption(options, "top", this.topAmount);
        return prefix + (options.length > 0 ? `?${options.join("&")}` : "");
      }
      addOption(options, name, values) {
        const explicit = this.explicitQuery[name];
        const urlName = "$" + name + "=";
        if (explicit) {
          options.push(urlName + explicit);
        } else if (values !== null && values !== void 0) {
          if (Array.isArray(values)) {
            if (values.length > 0) {
              options.push(urlName + values.join(","));
            }
          } else {
            options.push(urlName + values);
          }
        }
      }
      select(vars) {
        this.selects = parseSelects(vars);
        return this;
      }
      selectMore(vars) {
        this.selects = this.selects.concat(parseSelects(vars));
        return this;
      }
      explicit(query) {
        this.explicitQuery = query;
        return this;
      }
      expand(exps, selectVarFunc) {
        const expand = taggedExec(exps).toString();
        this.expandKeys.push(expand);
        const options = [];
        if (selectVarFunc) options.push(`$select=${parseSelects(selectVarFunc)}`);
        this.expands.push(expand + (options.length > 0 ? `(${options.join(";")})` : ""));
        return this;
      }
      filter(filter) {
        this.filters = parseWithTransform(filter);
        return this;
      }
      orFilter(filter) {
        if (this.filters) this.filters = Filter.or(this.filters, parseWithTransform(filter));
        else this.filter(filter);
        return this;
      }
      andFilter(filter) {
        if (this.filters) this.filters = Filter.and(this.filters, parseWithTransform(filter));
        else this.filter(filter);
        return this;
      }
      /**
       * @internal
       */
      order(varFunc, by) {
        this.ordering.push(parseWithTransform(varFunc) + " " + by);
        return this;
      }
      orderAsc(vars) {
        return this.order(vars, "asc");
      }
      orderDesc(vars) {
        return this.order(vars, "desc");
      }
      skip(amount) {
        this.skipAmount = amount;
        return this;
      }
      top(amount) {
        this.topAmount = amount;
        return this;
      }
      maxPageSize(size) {
        this.additionalHeaders.push(MaxPageSizeHeader(size));
        return this;
      }
      /**
       * Sets a header that lets you retrieve formatted values as well. Should be used after using select and expand of attributes.
       */
      includeFormattedValues() {
        this.additionalHeaders.push(FORMATTED_VALUES_HEADER);
        return this;
      }
      /**
       * Sets a header that lets you retrieve formatted values and lookup properties as well. Should be used after using select and expand of attributes.
       */
      includeFormattedValuesAndLookupProperties() {
        this.additionalHeaders.push(INCLUDE_ANNOTATIONS_HEADER);
        return this;
      }
      /**
       * Sets up the query to filter the entity using the provided FetchXML
       * @param xml The query in FetchXML format
       */
      useFetchXml(xml) {
        this.specialQuery = `?fetchXml=${encodeURIComponent(xml)}`;
        return this;
      }
      usePredefinedQuery(type, guid) {
        this.specialQuery = `?${type}=${guid}`;
        return this;
      }
    }
    XQW2.RetrieveMultipleRecords = RetrieveMultipleRecords;
    class RetrieveRecord extends Query {
      constructor(entitySetName, id, relatedNav) {
        super("GET");
        this.entitySetName = entitySetName;
        this.id = id;
        this.relatedNav = relatedNav;
        /**
         * @internal
         */
        this.selects = [];
        /**
         * @internal
         */
        this.expands = [];
        /**
         * @internal
         */
        this.expandKeys = [];
        this.id = stripGUID(id);
      }
      static Related(entityPicker, id, relatedPicker) {
        return new RetrieveRecord(taggedExec(entityPicker).toString(), id, taggedExec(relatedPicker).toString());
      }
      static Get(entityPicker, id) {
        return new RetrieveRecord(taggedExec(entityPicker).toString(), id);
      }
      handleResponse(req, successCallback, errorCallback) {
        EntityLinkHelper.followLinks(parseRetrievedData(req), this.expandKeys, this.additionalHeaders, successCallback, errorCallback);
      }
      select(varFunc) {
        this.selects = parseSelects(varFunc);
        return this;
      }
      selectMore(varFunc) {
        this.selects = this.selects.concat(parseSelects(varFunc));
        return this;
      }
      expand(exps, selectVarFunc, optArgs) {
        const expand = taggedExec(exps).toString();
        this.expandKeys.push(expand);
        const options = [];
        if (selectVarFunc) options.push(`$select=${parseSelects(selectVarFunc)}`);
        if (optArgs) {
          if (optArgs.top) options.push(`$top=${optArgs.top}`);
          if (optArgs.orderBy) options.push(`$orderby=${parseWithTransform(optArgs.orderBy)} ${optArgs.sortOrder !== 2 /* Descending */ ? "asc" : "desc"}`);
          if (optArgs.filter) options.push(`$filter=${parseWithTransform(optArgs.filter)}`);
        }
        this.expands.push(expand + (options.length > 0 ? `(${options.join(";")})` : ""));
        return this;
      }
      getQueryString() {
        let prefix = `${this.entitySetName}(${this.id})`;
        const options = [];
        if (this.selects.length > 0) options.push("$select=" + this.selects.join(","));
        if (this.expands.length > 0) options.push("$expand=" + this.expands.join(","));
        if (this.relatedNav) {
          prefix += `/${this.relatedNav}`;
        }
        return prefix + (options.length > 0 ? "?" + options.join("&") : "");
      }
      /**
       * Sets a header that lets you retrieve formatted values as well. Should be used after using select and expand of attributes.
       */
      includeFormattedValues() {
        this.additionalHeaders.push(FORMATTED_VALUES_HEADER);
        return this;
      }
      /**
       * Sets a header that lets you retrieve formatted values and lookup properties as well. Should be used after using select and expand of attributes.
       */
      includeFormattedValuesAndLookupProperties() {
        this.additionalHeaders.push(INCLUDE_ANNOTATIONS_HEADER);
        return this;
      }
    }
    XQW2.RetrieveRecord = RetrieveRecord;
    class CreateRecord extends Query {
      constructor(entityPicker, record) {
        super("POST");
        this.record = record;
        this.getObjectToSend = () => JSON.stringify(transformObject(this.record));
        this.entitySetName = taggedExec(entityPicker).toString();
      }
      handleResponse(req, successCallback, errorCallback) {
        const header = req.getResponseHeader("OData-EntityId");
        if (header !== null) successCallback(header.slice(-37, -1));
        else errorCallback(new Error("No valid OData-EntityId found in header."));
      }
      setData(record) {
        this.record = record;
        return this;
      }
      getQueryString() {
        return this.entitySetName;
      }
    }
    XQW2.CreateRecord = CreateRecord;
    class DeleteRecord extends Query {
      constructor(entityPicker, id) {
        super("DELETE");
        this.id = id;
        this.id = id !== void 0 ? stripGUID(id) : id;
        this.entitySetName = taggedExec(entityPicker).toString();
      }
      handleResponse(req, successCallback) {
        successCallback();
      }
      setId(id) {
        this.id = stripGUID(id);
        return this;
      }
      getQueryString() {
        return `${this.entitySetName}(${this.id})`;
      }
    }
    XQW2.DeleteRecord = DeleteRecord;
    class UpdateRecord extends Query {
      constructor(entityPicker, id, record) {
        super("PATCH");
        this.id = id;
        this.record = record;
        this.getObjectToSend = () => JSON.stringify(transformObject(this.record));
        this.id = id !== void 0 ? stripGUID(id) : id;
        this.entitySetName = taggedExec(entityPicker).toString();
      }
      handleResponse(req, successCallback) {
        successCallback();
      }
      setData(id, record) {
        this.id = stripGUID(id);
        this.record = record;
        return this;
      }
      getQueryString() {
        return `${this.entitySetName}(${this.id})`;
      }
    }
    XQW2.UpdateRecord = UpdateRecord;
    class AssociateRecordSingle extends Query {
      constructor(entityPicker, id, entityTargetPicker, targetid, relationPicker) {
        super("PUT");
        this.id = id;
        this.getObjectToSend = () => JSON.stringify(transformObject(this.record));
        this.entitySetName = taggedExec(entityPicker).toString();
        this.id = id !== void 0 ? stripGUID(id) : id;
        this.entitySetNameTarget = taggedExec(entityTargetPicker).toString();
        this.targetId = targetid !== void 0 ? stripGUID(targetid) : targetid;
        this.relation = taggedExec(relationPicker).toString();
        this.record = {};
        this.record["_id$" + this.entitySetNameTarget] = this.targetId;
      }
      handleResponse(req, successCallback) {
        successCallback();
      }
      setData(id, record) {
        this.id = stripGUID(id);
        this.record = record;
        return this;
      }
      getQueryString() {
        return `${this.entitySetName}(${this.id})/${this.relation}/$ref`;
      }
    }
    XQW2.AssociateRecordSingle = AssociateRecordSingle;
    class AssociateRecordCollection extends Query {
      constructor(entityPicker, id, entityTargetPicker, targetid, relationPicker) {
        super("POST");
        this.id = id;
        this.getObjectToSend = () => JSON.stringify(transformObject(this.record));
        this.entitySetName = taggedExec(entityPicker).toString();
        this.id = id !== void 0 ? stripGUID(id) : id;
        this.entitySetNameTarget = taggedExec(entityTargetPicker).toString();
        this.targetId = targetid !== void 0 ? stripGUID(targetid) : targetid;
        this.relation = taggedExec(relationPicker).toString();
        this.record = {};
        this.record["_id$" + this.entitySetNameTarget] = this.targetId;
      }
      handleResponse(req, successCallback) {
        successCallback();
      }
      setData(id, record) {
        this.id = stripGUID(id);
        this.record = record;
        return this;
      }
      getQueryString() {
        return `${this.entitySetName}(${this.id})/${this.relation}/$ref`;
      }
    }
    XQW2.AssociateRecordCollection = AssociateRecordCollection;
    class DisassociateRecord extends Query {
      constructor(entityName, id, rel, targetid) {
        super("DELETE");
        this.id = id;
        this.targetid = targetid;
        this.entitySetName = entityName;
        this.id = id !== void 0 ? stripGUID(id) : id;
        this.relation = rel;
        this.targetId = targetid !== void 0 ? stripGUID(targetid) : targetid;
      }
      static Single(entityPicker, id, relationPicker) {
        return new DisassociateRecord(taggedExec(entityPicker).toString(), id, taggedExec(relationPicker).toString());
      }
      static Collection(entityPicker, id, relationPicker, targetId) {
        return new DisassociateRecord(taggedExec(entityPicker).toString(), id, taggedExec(relationPicker).toString(), targetId);
      }
      handleResponse(req, successCallback) {
        successCallback();
      }
      setId(id) {
        this.id = stripGUID(id);
        return this;
      }
      getQueryString() {
        if (this.targetId === void 0 || this.targetId === null) {
          return `${this.entitySetName}(${this.id})/${this.relation}/$ref`;
        } else {
          return `${this.entitySetName}(${this.id})/${this.relation}(${this.targetId})/$ref`;
        }
      }
    }
    XQW2.DisassociateRecord = DisassociateRecord;
    function startsWith(needle, haystack) {
      return haystack.lastIndexOf(needle, 0) === 0;
    }
    function taggedExec(f, transformer) {
      return f(tagMatches(f, transformer));
    }
    const fPatt = /(?:function)*\s*\(?([a-zA-Z0-9_]+)\)?(?:\s?=>\s?\{?|\s?\{)+([\s\S]*[^\}])\}?$/m;
    function objRegex(oName) {
      return new RegExp("\\b" + oName + "\\.([a-zA-Z_$][0-9a-zA-Z_$]*)(\\.([a-zA-Z_$][0-9a-zA-Z_$]*))?", "g");
    }
    function analyzeFunc(f) {
      const m = f.toString().match(fPatt);
      if (!m) throw new Error(`XrmQuery: Unable to properly parse function: ${f.toString()}`);
      return { arg: m[1], body: m[2] };
    }
    function tagMatches(f, transformer) {
      const funcInfo = analyzeFunc(f);
      const regex = objRegex(funcInfo.arg);
      const transformerFunc = transformer ? transformer : (x) => x;
      const obj = {};
      let match;
      while ((match = regex.exec(funcInfo.body)) !== null) {
        if (!obj[match[1]]) {
          obj[match[1]] = XQW2.makeTag(transformerFunc(match[1]));
        }
        if (match[3]) {
          obj[match[1]][match[3]] = XQW2.makeTag(match[1] + "/" + transformerFunc(match[3]));
        }
      }
      return obj;
    }
    XQW2.ApiUrl = null;
    function getApiUrl() {
      if (XQW2.ApiUrl === null) XQW2.ApiUrl = `${getClientUrl()}/api/data/v9.2/`;
      return XQW2.ApiUrl;
    }
    XQW2.getApiUrl = getApiUrl;
    function getClientUrl() {
      let url = getClientUrlFromGlobalContext();
      if (url !== void 0) return url;
      url = getClientUrlFromUtility();
      if (url !== void 0) return url;
      url = getClientUrlFromXrmPage();
      if (url !== void 0) return url;
      throw new Error("Context is not available.");
    }
    function getClientUrlFromGlobalContext() {
      try {
        if (GetGlobalContext && GetGlobalContext().getClientUrl) {
          return GetGlobalContext().getClientUrl();
        }
      } catch (e) {
      }
      return void 0;
    }
    function getClientUrlFromUtility() {
      try {
        if (Xrm && Xrm.Utility && Xrm.Utility.getGlobalContext) {
          return Xrm.Utility.getGlobalContext().getClientUrl();
        }
      } catch (e) {
      }
      try {
        if (window && window.parent && window.parent.window) {
          const w = window.parent.window;
          if (w && w.Xrm && w.Xrm.Utility && w.Xrm.Utility.getGlobalContext) {
            return w.Xrm.Utility.getGlobalContext().getClientUrl();
          }
        }
      } catch (e) {
      }
      return void 0;
    }
    function getClientUrlFromXrmPage() {
      try {
        if (Xrm && Xrm.Page && Xrm.Page.context) {
          return Xrm.Page.context.getClientUrl();
        }
      } catch (e) {
      }
      return void 0;
    }
    function xrmQueryToCrm(name) {
      const endsWithUnderscoreGuid = name.match(/_guid$/);
      if (!endsWithUnderscoreGuid) return name;
      return `_${name.substring(0, endsWithUnderscoreGuid.index)}_value`;
    }
    function parseSelects(selectFunc) {
      return parseWithTransform(selectFunc).map((x) => x.toString());
    }
    function parseWithTransform(filterFunc) {
      return taggedExec(filterFunc, xrmQueryToCrm);
    }
    function transformObject(obj) {
      if (obj instanceof Date) {
        return obj;
      } else if (typeof obj === "string" && startsWith("{", obj) && endsWith(obj, "}")) {
        return obj.substring(1, obj.length - 1);
      } else if (obj instanceof Array) {
        const arr = [];
        obj.forEach((v, idx) => arr[idx] = transformObject(v));
        return arr;
      } else if (obj instanceof Object) {
        const newObj = {};
        Object.keys(obj).forEach((key) => parseAttribute(key, transformObject(obj[key]), newObj));
        return newObj;
      } else {
        return obj;
      }
    }
    function parseAttribute(key, val, newObj) {
      if (key.indexOf(BIND_ID) >= 0) {
        const lookupIdx = key.indexOf(BIND_ID);
        if (lookupIdx >= 0) {
          const setName = key.substring(lookupIdx + BIND_ID.length);
          newObj[`${key.substring(0, lookupIdx)}@odata.bind`] = `/${setName}(${val})`;
        }
      } else if (key.indexOf(ID_ID) >= 0) {
        const lookupIdx = key.indexOf(ID_ID);
        if (lookupIdx >= 0) {
          const setName = key.substring(lookupIdx + ID_ID.length);
          const url = getApiUrl();
          newObj[`${key.substring(0, lookupIdx)}@odata.id`] = `${url}${setName}(${val})`;
        }
      } else {
        newObj[key] = val;
      }
    }
  })(XQW || (XQW = {}));
  ((Filter2) => {
    const GUID_ENDING = "_value";
    const GUID_START = "_";
    function $in(val, listVal) {
      return queryFunc("In", val, listVal);
    }
    Filter2.$in = $in;
    function notIn(val, listVal) {
      return queryFunc("NotIn", val, listVal);
    }
    Filter2.notIn = notIn;
    function under(v1, v2) {
      return queryFunc("Under", v1, v2);
    }
    Filter2.under = under;
    function underOrEqual(v1, v2) {
      return queryFunc("UnderOrEqual", v1, v2);
    }
    Filter2.underOrEqual = underOrEqual;
    function notUnder(v1, v2) {
      return queryFunc("NotUnder", v1, v2);
    }
    Filter2.notUnder = notUnder;
    function above(v1, v2) {
      return queryFunc("Above", v1, v2);
    }
    Filter2.above = above;
    function equalUserId(prop) {
      return queryFunc("EqualUserId", prop);
    }
    Filter2.equalUserId = equalUserId;
    function notEqualUserId(prop) {
      return queryFunc("NotEqualUserId", prop);
    }
    Filter2.notEqualUserId = notEqualUserId;
    function equalBusinessId(prop) {
      return queryFunc("EqualBusinessId", prop);
    }
    Filter2.equalBusinessId = equalBusinessId;
    function notEqualBusinessId(prop) {
      return queryFunc("NotEqualBusinessId", prop);
    }
    Filter2.notEqualBusinessId = notEqualBusinessId;
    function queryFunc(funcName, val1, val2) {
      if (val2 !== void 0) {
        return `Microsoft.Dynamics.CRM.${funcName}(PropertyName='${parsePropertyName(getVal(val1))}',PropertyValues=${getVal(val2)})`;
      } else {
        return `Microsoft.Dynamics.CRM.${funcName}(PropertyName='${parsePropertyName(getVal(val1))}')`;
      }
    }
    function parsePropertyName(name) {
      const idxStart = name.indexOf(GUID_START);
      const idxEnd = name.indexOf(GUID_ENDING);
      if (idxStart === -1 || idxEnd === -1) return name;
      return `${name.substr(idxStart + 1, idxEnd - 1)}`;
    }
    function getVal(v) {
      if (v === null) return "null";
      if (typeof v === "string") return `'${encodeSpecialCharacters(v)}'`;
      if (v instanceof Date) return encodeSpecialCharacters(v.toISOString());
      if (v instanceof Array) return `[${v.map(getVal).join(",")}]`;
      return encodeSpecialCharacters(v.toString());
    }
    function encodeSpecialCharacters(queryString) {
      return encodeURI(queryString).replace(/'/g, "''").replace(/\+/g, "%2B").replace(/\//g, "%2F").replace(/\?/g, "%3F").replace(/#/g, "%23").replace(/&/g, "%26");
    }
  })(Filter || (Filter = {}));
  Object.assign(globalThis, { XrmQuery, Filter, XQW });
})();
