import { useState, useCallback, lazy, Suspense } from 'react';
import { DataProvider } from './DataContext.jsx';
import SplashScreen from './components/SplashScreen';
import Sidebar from './components/Sidebar';
import RightSidebar from './sidebars/RightSidebar';
import SearchHome from './pages/SearchHome';

// Dashboard pages — eagerly loaded (core dashboard)
import CommandCenter from './pages/CommandCenter';
import ScanEngine from './pages/ScanEngine';
import SettingsPage from './pages/SettingsPage';

// Dashboard pages — lazy loaded (code-split)
const SmartCleanup = lazy(() => import('./pages/SmartCleanup'));
const StorageTimeline = lazy(() => import('./pages/StorageTimeline'));
const FileMonitor = lazy(() => import('./pages/FileMonitor'));
const SearchResults = lazy(() => import('./pages/SearchResults'));
const Achievements = lazy(() => import('./pages/Achievements'));
const DataInsights = lazy(() => import('./pages/DataInsights'));

function PageLoader() {
  return (
    <div className="flex items-center justify-center h-full">
      <div className="w-8 h-8 border-2 border-t-[var(--accent-cyan)] border-[var(--border-subtle)] rounded-full animate-spin" />
    </div>
  );
}

function App() {
  const [currentPage, setCurrentPage] = useState('search-home');
  const [searchQuery, setSearchQuery] = useState('');
  const [isTransitioning, setIsTransitioning] = useState(false);

  // Show splash only once per session
  const [showSplash, setShowSplash] = useState(() => {
    try {
      return !sessionStorage.getItem('deepsearch-splash-seen');
    } catch {
      return true;
    }
  });

  const handleSplashComplete = useCallback(() => {
    setShowSplash(false);
    try {
      sessionStorage.setItem('deepsearch-splash-seen', '1');
    } catch {
      // sessionStorage unavailable
    }
  }, []);

  const navigate = useCallback((pageId) => {
    if (pageId === currentPage) return;
    setIsTransitioning(true);
    setTimeout(() => {
      setCurrentPage(pageId);
      setIsTransitioning(false);
    }, 150);
  }, [currentPage]);

  // Search mode: search-home and search-results render full-width without sidebars
  // and WITHOUT the DataContext polling tree
  const isSearchMode = currentPage === 'search-home' || currentPage === 'search-results';

  const handleSearch = useCallback((query) => {
    setSearchQuery(query);
    setCurrentPage('search-results');
  }, []);

  const handleBackToSearch = useCallback(() => {
    setCurrentPage('search-home');
  }, []);

  const handleOpenDashboard = useCallback(() => {
    setCurrentPage('command-center');
  }, []);

  // Render search-mode pages (no DataContext, no sidebars)
  const renderSearchPage = () => {
    switch (currentPage) {
      case 'search-home':
        return (
          <SearchHome
            onSearch={handleSearch}
            onOpenDashboard={handleOpenDashboard}
          />
        );
      case 'search-results':
        return (
          <Suspense fallback={<PageLoader />}>
            <SearchResults
              query={searchQuery}
              onBack={handleBackToSearch}
              onOpenDashboard={handleOpenDashboard}
              onSearch={handleSearch}
            />
          </Suspense>
        );
      default:
        return null;
    }
  };

  // Render dashboard-mode pages (inside DataContext)
  const renderDashboardPage = () => {
    switch (currentPage) {
      case 'command-center': return <CommandCenter />;
      case 'scan':
      case 'scan-engine': return <ScanEngine />;
      case 'settings': return <SettingsPage />;
      case 'achievements': return <Suspense fallback={<PageLoader />}><Achievements /></Suspense>;
      case 'insights': return <Suspense fallback={<PageLoader />}><DataInsights /></Suspense>;
      case 'cleanup': return <Suspense fallback={<PageLoader />}><SmartCleanup /></Suspense>;
      case 'storage': return <Suspense fallback={<PageLoader />}><StorageTimeline /></Suspense>;
      case 'monitor': return <Suspense fallback={<PageLoader />}><FileMonitor /></Suspense>;
      default: return <CommandCenter />;
    }
  };

  return (
    <>
      {showSplash && <SplashScreen onComplete={handleSplashComplete} />}

      {isSearchMode ? (
        /* Search mode — full-width, NO sidebars, NO DataContext polling */
        <div
          className={`h-screen overflow-hidden transition-opacity duration-500 ${showSplash ? 'opacity-0' : 'opacity-100'}`}
          style={{ background: 'var(--bg-shell)' }}
        >
          {renderSearchPage()}
        </div>
      ) : (
        /* Dashboard mode — sidebars + full DataContext polling tree */
        <DataProvider>
          <div
            className={`flex h-screen overflow-hidden transition-opacity duration-500 ${showSplash ? 'opacity-0' : 'opacity-100'}`}
            style={{ background: 'var(--bg-shell)' }}
          >
            <Sidebar currentPage={currentPage} onNavigate={navigate} />
            <main className={`flex-1 transition-opacity duration-200 relative overflow-hidden ${isTransitioning ? 'opacity-0' : 'opacity-100'}`}>
              {renderDashboardPage()}
            </main>
            <RightSidebar currentPage={currentPage} />
          </div>
        </DataProvider>
      )}
    </>
  );
}

export default App;
