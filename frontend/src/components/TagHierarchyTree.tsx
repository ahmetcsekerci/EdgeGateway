// =====================================================
// EdgeGateway — Tag Area/Equipment hierarchy tree.
//
// Derives an Area → Equipment → Tag hierarchy from the tag id's natural path
// (dotted OPC UA browse names, MQTT slash topics, or PREFIX_underscore ids),
// with no schema change. Selecting a node filters the tag table to that subtree.
// =====================================================

import { useMemo, useState } from "react";
import { ChevronRight, ChevronDown, Folder, FolderTree, Layers } from "lucide-react";
import type { TagDefinition } from "@/api/types";

/**
 * Derives hierarchy segments from a tag id. The LAST segment is the tag leaf;
 * the preceding segments are the Area/Equipment path.
 *   "ns=3;s=Plant.Boiler1.Temp" → ["Plant","Boiler1","Temp"]
 *   "plant/line1/flow"          → ["plant","line1","flow"]
 *   "EM_VOLTAGE_L1"             → ["EM","VOLTAGE_L1"]
 */
export function tagPathSegments(tagId: string): string[] {
  let s = tagId ?? "";
  // OPC UA string identifier: keep the browse path after the last "s=".
  const sIdx = s.lastIndexOf("s=");
  if (sIdx >= 0 && s.includes(";")) s = s.slice(sIdx + 2);
  s = s.replace(/\//g, "."); // slash topics → dotted path
  let segs = s.split(".").map((x) => x.trim()).filter(Boolean);
  // Single flat id with an underscore prefix (e.g. "EM_VOLTAGE_L1") → area + rest.
  if (segs.length === 1 && segs[0].includes("_")) {
    const parts = segs[0].split("_");
    if (parts.length >= 2) segs = [parts[0], parts.slice(1).join("_")];
  }
  return segs.length ? segs : [tagId || "(unnamed)"];
}

interface TreeNode {
  name: string;
  path: string[];
  children: Map<string, TreeNode>;
  count: number;
}

function buildTree(tags: TagDefinition[]): TreeNode {
  const root: TreeNode = { name: "", path: [], children: new Map(), count: 0 };
  for (const t of tags) {
    const segs = tagPathSegments(t.tagId);
    const folder = segs.length > 1 ? segs.slice(0, -1) : ["(ungrouped)"];
    root.count++;
    let node = root;
    for (const seg of folder) {
      let child = node.children.get(seg);
      if (!child) {
        child = { name: seg, path: [...node.path, seg], children: new Map(), count: 0 };
        node.children.set(seg, child);
      }
      child.count++;
      node = child;
    }
  }
  return root;
}

/** Bir etiketin türetilmiş yolu verilen önek ile başlıyor mu? */
export function matchesPrefix(tagId: string, prefix: string[]): boolean {
  if (prefix.length === 0) return true;
  const segs = tagPathSegments(tagId);
  const folder = segs.length > 1 ? segs.slice(0, -1) : ["(ungrouped)"];
  if (folder.length < prefix.length) return false;
  return prefix.every((p, i) => folder[i] === p);
}

const samePath = (a: string[], b: string[]) =>
  a.length === b.length && a.every((x, i) => x === b[i]);

function NodeRow({
  node,
  depth,
  selected,
  onSelect,
}: {
  node: TreeNode;
  depth: number;
  selected: string[];
  onSelect: (p: string[]) => void;
}) {
  const [open, setOpen] = useState(depth < 1);
  const children = [...node.children.values()].sort((a, b) => a.name.localeCompare(b.name));
  const hasChildren = children.length > 0;
  const isSel = samePath(node.path, selected);

  return (
    <div>
      <div
        className={`flex items-center gap-1 pr-2 py-1 rounded cursor-pointer text-xs ${
          isSel ? "bg-industrial-900/50 text-industrial-200" : "text-gray-300 hover:bg-gray-800/60"
        }`}
        style={{ paddingLeft: 6 + depth * 12 }}
        onClick={() => onSelect(node.path)}
      >
        <button
          onClick={(e) => { e.stopPropagation(); if (hasChildren) setOpen((v) => !v); }}
          className={`shrink-0 ${hasChildren ? "text-gray-500 hover:text-gray-300" : "opacity-0"}`}
        >
          {open ? <ChevronDown size={12} /> : <ChevronRight size={12} />}
        </button>
        <Folder size={12} className="shrink-0 text-amber-500/70" />
        <span className="truncate flex-1">{node.name}</span>
        <span className="text-[10px] text-gray-500 tabular-nums">{node.count}</span>
      </div>
      {open && hasChildren && (
        <div>
          {children.map((c) => (
            <NodeRow key={c.name} node={c} depth={depth + 1} selected={selected} onSelect={onSelect} />
          ))}
        </div>
      )}
    </div>
  );
}

export default function TagHierarchyTree({
  tags,
  selected,
  onSelect,
}: {
  tags: TagDefinition[];
  selected: string[];
  onSelect: (path: string[]) => void;
}) {
  const root = useMemo(() => buildTree(tags), [tags]);
  const top = [...root.children.values()].sort((a, b) => a.name.localeCompare(b.name));

  return (
    <div className="w-60 shrink-0 border-r border-gray-800 bg-gray-950/40 overflow-y-auto">
      <div className="px-3 py-2 border-b border-gray-800 flex items-center gap-1.5 text-[11px] uppercase tracking-wider text-gray-500">
        <FolderTree size={13} /> Hierarchy
      </div>
      <div
        className={`flex items-center gap-1.5 px-3 py-1.5 text-xs cursor-pointer ${
          selected.length === 0 ? "bg-industrial-900/50 text-industrial-200" : "text-gray-300 hover:bg-gray-800/60"
        }`}
        onClick={() => onSelect([])}
      >
        <Layers size={12} /> All tags
        <span className="ml-auto text-[10px] text-gray-500 tabular-nums">{root.count}</span>
      </div>
      <div className="py-1">
        {top.map((n) => (
          <NodeRow key={n.name} node={n} depth={0} selected={selected} onSelect={onSelect} />
        ))}
        {top.length === 0 && (
          <div className="px-3 py-4 text-center text-[11px] text-gray-600">No tags.</div>
        )}
      </div>
    </div>
  );
}
