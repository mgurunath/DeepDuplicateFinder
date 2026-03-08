import { useState, useCallback } from 'react';
import Sidebar from './components/Sidebar';
import RightSidebar from './sidebars/RightSidebar';
import CommandCenter from './pages/CommandCenter';
import ScanEngine from './pages/ScanEngine';
import SettingsPage from './pages/SettingsPage';
import Achievements from './pages/Achievements';
import DataInsights from './pages/DataInsights';

function App() {
  const [currentPage, setCurrentPage] = useState('command-center');
  const [isTransitioning, setIsTransitioning] = useState(false);

  const navigate = useCallback((pageId) => {
    if (pageId === currentPage) return;
    setIsTransitioning(true);
    setTimeout(() => {
      setCurrentPage(pageId);
      setIsTransitioning(false);
    }, 200);
  }, [currentPage]);

  const renderPage = () => {
    switch (currentPage) {
      case 'command-center': return <CommandCenter />;
      case 'scan':
      case 'scan-engine': return <ScanEngine />;
      case 'settings': return <SettingsPage />;
      case 'achievements': return <Achievements />;
      case 'insights': return <DataInsights />;
      default: return <CommandCenter />;
    }
  };

  return (
    <div className="flex h-screen bg-[#020617] overflow-hidden">
      <Sidebar currentPage={currentPage} onNavigate={navigate} />
      <main className={`flex-1 transition-opacity duration-200 relative overflow-hidden ${isTransitioning ? 'opacity-0' : 'opacity-100'}`}>
        {renderPage()}
      </main>
      <RightSidebar currentPage={currentPage} />
    </div>
  );
}

export default App;
