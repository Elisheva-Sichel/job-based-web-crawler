import { useState } from 'react'
import { api, errorMessage } from '../api/client'
import type { PageLink, PageNode } from '../api/types'
import { formatRatio, shortUrl } from '../format'
import { StatusBadge } from './Feedback'

interface TreeProps {
  jobId: string
  roots: PageNode[]
  baseHost: string
}

export function PageTree({ jobId, roots, baseHost }: TreeProps) {
  if (roots.length === 0) return <p className="muted">No pages were crawled.</p>

  return (
    <ul className="tree" role="tree">
      {roots.map((node) => (
        <TreeNode key={node.pageId} jobId={jobId} node={node} baseHost={baseHost} />
      ))}
    </ul>
  )
}

function TreeNode({ jobId, node, baseHost }: { jobId: string; node: PageNode; baseHost: string }) {
  const [expanded, setExpanded] = useState(node.depth < 1)
  const hasChildren = node.children.length > 0

  return (
    <li role="treeitem" aria-expanded={hasChildren ? expanded : undefined}>
      <div className="tree-row">
        <button
          type="button"
          className="toggle"
          onClick={() => setExpanded((v) => !v)}
          disabled={!hasChildren}
          aria-label={expanded ? 'Collapse' : 'Expand'}
        >
          {hasChildren ? (expanded ? '▾' : '▸') : '·'}
        </button>
        <a href={node.url} target="_blank" rel="noreferrer" title={node.url} className="tree-url">
          {shortUrl(node.url, baseHost)}
        </a>
        <span className="ratio" title="Domain Link Ratio = internal links / all links">
          ratio {formatRatio(node.domainLinkRatio)}
        </span>
        <span className="muted small">
          {node.internalLinkCount}/{node.outgoingLinkCount} internal
        </span>
        {node.status !== 'Crawled' && <StatusBadge status={node.status} />}
        {node.error && <span className="muted small">{node.error}</span>}
        {node.outgoingLinkCount > 0 && <LinksToggle jobId={jobId} pageId={node.pageId} baseHost={baseHost} />}
      </div>

      {hasChildren && expanded && (
        <ul role="group">
          {node.children.map((child) => (
            <TreeNode key={child.pageId} jobId={jobId} node={child} baseHost={baseHost} />
          ))}
        </ul>
      )}
    </li>
  )
}

/** Outgoing links are loaded on demand, so the tree request stays small. */
function LinksToggle({ jobId, pageId, baseHost }: { jobId: string; pageId: number; baseHost: string }) {
  const [open, setOpen] = useState(false)
  const [links, setLinks] = useState<PageLink[] | null>(null)
  const [error, setError] = useState<string | null>(null)

  const toggle = async () => {
    setOpen((v) => !v)
    if (links || open) return
    try {
      setError(null)
      setLinks(await api.getLinks(jobId, pageId))
    } catch (e) {
      setError(errorMessage(e))
    }
  }

  return (
    <>
      <button type="button" className="link-button small" onClick={toggle}>
        {open ? 'hide links' : 'links'}
      </button>
      {open && (
        <div className="links">
          {error && <span className="error-text">{error}</span>}
          {!error && !links && <span className="muted">Loading…</span>}
          {links?.map((link) => (
            <div key={link.url} className={link.isInternal ? 'link-internal' : 'link-external'}>
              {link.isInternal ? 'internal' : 'external'} · {shortUrl(link.url, baseHost)}
            </div>
          ))}
        </div>
      )}
    </>
  )
}
