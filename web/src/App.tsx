import { BrowserRouter, Link, NavLink, Route, Routes } from 'react-router-dom'
import { HistoryPage } from './pages/HistoryPage'
import { JobDetailsPage } from './pages/JobDetailsPage'
import { StartCrawlPage } from './pages/StartCrawlPage'

export default function App() {
  return (
    <BrowserRouter>
      <header className="header">
        <Link to="/" className="brand">
          Web Crawler
        </Link>
        <nav>
          <NavLink to="/" end>
            Start Crawl
          </NavLink>
          <NavLink to="/history">History</NavLink>
        </nav>
      </header>
      <main className="main">
        <Routes>
          <Route path="/" element={<StartCrawlPage />} />
          <Route path="/jobs/:jobId" element={<JobDetailsPage />} />
          <Route path="/history" element={<HistoryPage />} />
          <Route path="*" element={<p>Page not found. <Link to="/">Start a crawl</Link></p>} />
        </Routes>
      </main>
    </BrowserRouter>
  )
}
